using System.Text.Json.Serialization;
using PascalABCCompiler.Contracts.CodeCompletion;

namespace FullLineCompletionLspPlugin
{
    public class FullLineCompletionProvider : IInlineCompletionProvider
    {
        public bool IsEnabled => true;

        private readonly LlamaServerManager serverManager;
        private readonly HttpClient client;
        private PromptBuilder? promptBuilder;
        private CompletionClient? completionClient;
        private string? currentBaseUrl;

        private const int MAX_TOKENS_TO_GENERATE = 32;
        // Несколько вариантов за один запрос: температура должна быть > 0,
        // иначе при n > 1 модель вернёт одинаковые жадные продолжения.
        internal const int CANDIDATES_TO_GENERATE = 4;
        internal const float TEMPERATURE_PARAM = 0.2f;
        private const float MIN_TOKEN_PROBABILITY_DYN_THRESHOLD = 0.1f;
        private const int SERVER_RESPONSE_AWAIT_TIMEOUT = 5;

        public FullLineCompletionProvider(LlamaServerManager serverManager)
        {
            this.serverManager = serverManager;

            client = new HttpClient()
            {
                Timeout = TimeSpan.FromSeconds(SERVER_RESPONSE_AWAIT_TIMEOUT)
            };
        }

        /// <summary>
        /// Дожидается готовности сервера моделей (см. LlamaServerManager) и
        /// подключает клиенты к его базовому URL. Пустая строка — сервер
        /// недоступен, дополнение не предлагаем.
        /// </summary>
        private async Task<string> EnsureBaseUrlAsync(CancellationToken cancellationToken)
        {
            var baseUrl = await serverManager.Ready.WaitAsync(cancellationToken);
            if (string.IsNullOrEmpty(baseUrl))
                return string.Empty;

            if (baseUrl != currentBaseUrl)
            {
                completionClient = new CompletionClient(client, baseUrl);
                promptBuilder = new PromptBuilder(client, baseUrl);
                currentBaseUrl = baseUrl;
            }
            return baseUrl;
        }

        public async Task<string> GetCompletionAsync(CodeCompletionContext context, CancellationToken cancellationToken)
        {
            try
            {
                var baseUrl = await EnsureBaseUrlAsync(cancellationToken);
                if (baseUrl.Length == 0)
                    return string.Empty;

                // Формируем чистый FIM-промпт
                var promptData = await promptBuilder!.BuildPromptAsync(
                    context.FullText,
                    context.CaretOffset,
                    context.FileName,
                    cancellationToken);

                if (promptData == null)
                    return string.Empty;

                var requestBody = new RequestBody
                {
                    Prompt = promptData.ToString(),
                    MaxNewTokens = MAX_TOKENS_TO_GENERATE,
                    StopStrings = new[] {
                        "\r",
                        "\n",
                        "<|endoftext|>",
                        "<|fim_prefix|>",
                        "<|fim_middle|>",
                        "<|fim_suffix|>",
                        "<|fim_pad|>"
                    },
                    Temperature = TEMPERATURE_PARAM,
                    MinP = MIN_TOKEN_PROBABILITY_DYN_THRESHOLD,
                    N = CANDIDATES_TO_GENERATE,
                    Logprobs = 1,
                    ParseSpecial = true
                };

                var candidates = await completionClient!.GetCompletionAsync(requestBody, cancellationToken);
                if (candidates.Count == 0)
                    return string.Empty;

                // Самый вероятный вариант — первый; если он не проходит
                // фильтр синтаксиса, берём следующий по вероятности.
                // Одинаковые тексты схлопываем
                // до одного — самого вероятного, чтобы не парсить их повторно.
                var ordered = OrderCandidatesByProbability(candidates);

                try
                {
                    // Разбор baseline и кандидатов синхронный и нативно не отменяется:
                    // для уже отменённого запроса не начинаем его вовсе.
                    cancellationToken.ThrowIfCancellationRequested();
                    
                    using var filter = new SyntaxCompletionFilter(
                        context.FullText, context.CaretOffset, context.Line, context.Column);

                    // Суффикс после курсора нужен, чтобы отрезать у кандидата
                    // хвост, дублирующий уже готовый текст (см. SuffixOverlapTrimmer).
                    ReadOnlySpan<char> suffix = context.FullText.AsSpan(context.CaretOffset);

                    foreach (var candidate in ordered)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        string text = candidate.Text;
                        if (string.IsNullOrEmpty(text))
                            return text;

                        string trimmed = SuffixOverlapTrimmer.Trim(text, suffix);
                        if (trimmed.Length == 0)
                        {
                            // Кандидат целиком повторяет начало суффикса — вставлять нечего.
                            continue;
                        }

                        if (filter.IsAcceptable(trimmed))
                            return trimmed;

                        // Обрезка могла отрезать не дубль, а нужный символ:
                        // например, completion `Sin(x)` перед суффиксом `);`
                        // даёт корректное `writeln(Sin(x));`, а обрезанное
                        // `Sin(x` ломает скобки. Тогда пробуем исходный вариант.
                        if (trimmed.Length != text.Length && filter.IsAcceptable(text))
                            return text;
                    }

                    return string.Empty;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[fullline] syntax filter failed: {ex}");
                    // Парсер недоступен или упал — не ломаем дополнение,
                    // отдаём самый вероятный вариант без фильтра.
                    return ordered[0].Text;
                }
            }
            catch (OperationCanceledException)
            {
                // Запрос был отменен
                throw;
            }
            catch
            {
                // Локальный сервер упал или не запущен — пока молча пропускаем
                return string.Empty;
            }
        }

        internal static List<CompletionCandidate> OrderCandidatesByProbability(
            IReadOnlyList<CompletionCandidate> candidates)
        {
            return candidates
                .OrderByDescending(candidate => candidate.LogProbability ?? double.NegativeInfinity)
                .ThenBy(candidate => candidate.Index)
                .DistinctBy(candidate => candidate.Text)
                .ToList();
        }
    }

    internal sealed class RequestBody
    {
        [JsonPropertyName("prompt")]
        public string Prompt { get; set; } = string.Empty;

        [JsonPropertyName("max_tokens")]
        public int MaxNewTokens { get; set; }

        [JsonPropertyName("stop")]
        public string[] StopStrings { get; set; } = Array.Empty<string>();

        [JsonPropertyName("temperature")]
        public float Temperature { get; set; }

        [JsonPropertyName("min_p")]
        public float MinP { get; set; }

        [JsonPropertyName("parse_special")]
        public bool ParseSpecial { get; set; }

        [JsonPropertyName("n")]
        public int N { get; set; } = 1;

        [JsonPropertyName("logprobs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Logprobs { get; set; }

        [JsonPropertyName("logit_bias")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int[][]? LogitBias { get; set; }
    }
}

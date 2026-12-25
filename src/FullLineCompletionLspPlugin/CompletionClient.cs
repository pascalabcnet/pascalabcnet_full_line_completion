using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using System.Net;

namespace FullLineCompletionLspPlugin
{
    internal sealed record CompletionCandidate(string Text, double? LogProbability, int Index);

    internal class CompletionClient
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        private readonly string baseUrl;
        private readonly HttpClient client;

        public CompletionClient(HttpClient client, string baseUrl = "http://localhost:8080")
        {
            this.baseUrl = baseUrl.TrimEnd('/');
            this.client = client;
        }

        public async Task<IReadOnlyList<CompletionCandidate>> GetCompletionAsync(
            RequestBody requestBody, CancellationToken cancellationToken)
        {
            var (response, responseJson) = await SendAsync(requestBody, cancellationToken);
            using (response)
            {
                if (response.StatusCode == HttpStatusCode.BadRequest && requestBody.N > 1)
                {
                    // Внешний llama-server мог быть запущен с --parallel 1:
                    // несколько вариантов за один запрос он не принимает.
                    var single = await SendAsync(WithCandidates(requestBody, 1), cancellationToken);
                    using (single.Response)
                        return ParseCandidates(single.Response, single.Json);
                }

                return ParseCandidates(response, responseJson);
            }
        }

        private async Task<(HttpResponseMessage Response, string Json)> SendAsync(
            RequestBody requestBody, CancellationToken cancellationToken)
        {
            string json = JsonSerializer.Serialize(requestBody);
            // Отправляем асинхронный запрос с поддержкой отмены (если пользователь продолжил печатать)
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await client.PostAsync(baseUrl + "/v1/completions", content, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return (response, string.Empty);

            string responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            return (response, responseJson);
        }

        private static IReadOnlyList<CompletionCandidate> ParseCandidates(
            HttpResponseMessage response, string responseJson)
        {
            if (!response.IsSuccessStatusCode || string.IsNullOrEmpty(responseJson))
                return Array.Empty<CompletionCandidate>();

            var result = JsonSerializer.Deserialize<LlamaCompletionResponse>(responseJson, JsonOptions);
            if (result?.Choices is null || result.Choices.Count == 0)
                return Array.Empty<CompletionCandidate>();

            var candidates = new List<CompletionCandidate>(result.Choices.Count);
            for (int i = 0; i < result.Choices.Count; i++)
            {
                var choice = result.Choices[i];
                if (choice is null)
                    continue;

                candidates.Add(new CompletionCandidate(
                    choice.Text ?? string.Empty,
                    choice.Logprobs?.SumLogProbability(),
                    choice.Index ?? i));
            }

            return candidates;
        }

        private static RequestBody WithCandidates(RequestBody source, int count) => new()
        {
            Prompt = source.Prompt,
            MaxNewTokens = source.MaxNewTokens,
            StopStrings = source.StopStrings,
            Temperature = source.Temperature,
            MinP = source.MinP,
            ParseSpecial = source.ParseSpecial,
            LogitBias = source.LogitBias,
            N = count,
            Logprobs = source.Logprobs
        };
    }

    internal sealed class LlamaCompletionResponse
    {
        [JsonPropertyName("choices")]
        public List<LlamaChoice> Choices { get; set; } = new List<LlamaChoice>();
    }

    internal sealed class LlamaChoice
    {
        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;

        [JsonPropertyName("finish_reason")]
        public string FinishReason { get; set; } = string.Empty;

        [JsonPropertyName("index")]
        public int? Index { get; set; }

        [JsonPropertyName("logprobs")]
        public LlamaLogprobs? Logprobs { get; set; }
    }

    internal sealed class LlamaLogprobs
    {
        // Текущий формат llama-server (OpenAI-совместимый): content[].logprob.
        [JsonPropertyName("content")]
        public List<LlamaLogprobEntry>? Content { get; set; }

        // Старый формат /v1/completions: token_logprobs[].
        [JsonPropertyName("token_logprobs")]
        public List<double?>? TokenLogprobs { get; set; }

        /// <summary>
        /// Логарифм вероятности полученной последовательности (сумма logprob
        /// всех сгенерированных токенов, включая завершающий EOS).
        /// null — сервер не вернул logprobs.
        /// </summary>
        public double? SumLogProbability()
        {
            if (Content is { Count: > 0 })
                return Sum(Content.Select(entry => entry?.Logprob));

            if (TokenLogprobs is { Count: > 0 })
                return Sum(TokenLogprobs);

            return null;
        }

        private static double? Sum(IEnumerable<double?> values)
        {
            double sum = 0;
            bool any = false;
            foreach (var value in values)
            {
                if (value is not double logprob)
                    continue;
                sum += logprob;
                any = true;
            }
            return any ? sum : null;
        }
    }

    internal sealed class LlamaLogprobEntry
    {
        [JsonPropertyName("logprob")]
        public double? Logprob { get; set; }
    }
}

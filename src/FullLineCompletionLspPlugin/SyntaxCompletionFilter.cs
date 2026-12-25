using TreeSitter;
using Parser = TreeSitter.Parser;

namespace FullLineCompletionLspPlugin
{
    /// <summary>
    /// Отсеивает варианты дополнения, которые вносят в PascalABC.NET-код
    /// синтаксические ошибки. Разбор выполняет tree-sitter
    /// (пакет PascalABCNet.TreeSitter), ошибки — узлы ERROR и MISSING.
    ///
    /// Сравниваются не только количества ERROR/MISSING, но и их спаны
    /// (тип + координаты): recovery-парсер может «переставить» ошибку,
    /// сохранив прежнее количество узлов, а такой вариант всё равно битый.
    /// </summary>
    internal sealed class SyntaxCompletionFilter : IDisposable
    {
        // Грамматика загружается один раз; парсер не потокобезопасен,
        // поэтому на каждый запрос создаётся свой экземпляр Parser.
        private static readonly Lazy<Language> SharedLanguage =
            new(TreeSitterNativeLoader.LoadLanguage, LazyThreadSafetyMode.ExecutionAndPublication);

        private readonly string source;
        private readonly int caretOffset;
        private readonly Point caretPoint;
        private readonly Parser parser;
        private readonly Tree baselineTree;
        private readonly ErrorStats baseline;

        public SyntaxCompletionFilter(string source, int caretOffset, int caretLine, int caretColumn)
        {
            this.source = source;
            this.caretOffset = Math.Clamp(caretOffset, 0, source.Length);
            // Позиция приходит из LSP (CodeCompletionContext.Line/Column) в
            // UTF-16 code units — ровно то, что ждёт tree-sitter при UTF16LE.
            caretPoint = new Point(caretLine, caretColumn);
            parser = new Parser(SharedLanguage.Value);
            baselineTree = parser.Parse(source)
                ?? throw new InvalidOperationException("tree-sitter returned null tree.");

            baseline = CollectErrors(baselineTree);
        }

        /// <summary>
        /// true — после вставки completion в позицию курсора не появляется
        /// новых синтаксических ошибок. Ошибки, которые уже были в исходном
        /// тексте (например, в соседней строке), не мешают.
        /// </summary>
        public bool IsAcceptable(string completion)
        {
            if (string.IsNullOrEmpty(completion))
                return true;

            int insertStart = caretOffset;
            int insertEnd = caretOffset + completion.Length;
            string completed = string.Concat(
                source.AsSpan(0, caretOffset),
                completion,
                source.AsSpan(caretOffset));

            // Инкрементальный разбор: копию исходного дерева помечаем вставкой
            // и передаём парсеру как oldTree — неизменные поддеревья переиспользуются,
            // перепарсивается только окрестность курсора. Копия нужна потому, что
            // Edit мутирует дерево, а baseline нужен для каждого из вариантов.
            var edit = new Edit
            {
                StartIndex = insertStart,
                OldEndIndex = insertStart,
                NewEndIndex = insertEnd,
                StartPosition = caretPoint,
                OldEndPosition = caretPoint,
                NewEndPosition = AdvancePoint(caretPoint, completion)
            };
            using var editedBaseline = baselineTree.Copy();
            editedBaseline.Edit(edit);

            using var tree = parser.Parse(completed, editedBaseline)
                ?? throw new InvalidOperationException("tree-sitter returned null tree.");
            var completedErrors = CollectErrors(tree);

            // Быстрый отказ: ошибок стало больше, чем было.
            // В этом случае в completedErrors точно есть спан, которого не было
            // в baseline (включая ERROR/MISSING выше или ниже вставленного
            // фрагмента: например, незакрытый begin даёт MISSING end в конце файла).
            if (completedErrors.Errors > baseline.Errors
                || completedErrors.Missings > baseline.Missings)
                return false;

            // Ожидаемые спаны: baseline-ошибки, пересчитанные так, как будто
            // вставка уже сделана (их координаты после курсора сдвинуты на
            // длину completion). Это мультимножество: одинаковые ERROR/MISSING
            // в baseline возможны, поэтому храним количество вхождений.
            var expected = BuildShiftedBaselineSpans(baseline.Spans, insertStart, completion.Length);

            // Каждый ERROR/MISSING из готового текста должен либо совпасть
            // со сдвинутой старой ошибкой, либо удовлетворять wrapper-исключению.
            // Иначе это новая или изменившаяся ошибка — кандидат битый.
            foreach (var span in completedErrors.Spans)
            {
                var key = (span.Kind, span.Start, span.End);
                bool isExistingError = expected.TryGetValue(key, out int remaining) && remaining > 0;
                if (isExistingError)
                {
                    // Старая ошибка на месте (возможно, сдвинулась из-за вставки).
                    // Если она накрывает вставленный фрагмент, всё равно проверяем,
                    // что сама вставка разобралась чисто: recovery-парсер мог втянуть
                    // новые битые токены в тот же самый узел ERROR, не изменив его
                    // тип и не дав количеству ошибок вырасти.
                    if (span.Covers(insertStart, insertEnd)
                        && !IsInsertedRangeParsedCleanly(tree.RootNode, insertStart, insertEnd))
                        return false;

                    expected[key] = remaining - 1;
                    continue;
                }

                // Спан не совпал ни с одной сдвинутой старой ошибкой.
                // Единственное исключение — wrapper-случай: один общий ERROR
                // покрывает весь фрагмент, а внутри него валидный код разобрался
                // в нормальные узлы (например, вставка внутрь давно битого блока).
                if (span.Covers(insertStart, insertEnd)
                    && IsInsertedRangeParsedCleanly(tree.RootNode, insertStart, insertEnd))
                    continue;

                // Новая ошибка, изменившийся тип или переместившийся спан.
                return false;
            }

            // Неиспользованные expected-спаны — это старые ошибки, которые
            // кандидат исправил или убрал; это нормально, отказ не нужен.
            return true;
        }

        public void Dispose()
        {
            baselineTree.Dispose();
            parser.Dispose();
        }

        /// <summary>
        /// Пересчитывает спаны baseline так, как они выглядели бы после вставки
        /// строки длины <paramref name="insertionLength"/> в позицию
        /// <paramref name="insertStart"/>.
        ///
        /// Координаты tree-sitter — UTF-16 индексы в строке (как и индексы
        /// string в C#), поэтому сдвиг можно делать обычным сложением.
        ///
        /// Правила сдвига:
        ///  - начало сдвигается, если стоит на курсоре или правее него
        ///    (Start &gt;= insertStart): вставка оказалась перед этим узлом;
        ///  - конец сдвигается, только если он строго правее курсора
        ///    (End &gt; insertStart): узел, закончившийся ровно в точке курсора,
        ///    остался перед вставкой;
        ///  - нулевой по ширине MISSING (Start == End): сдвигаем обе координаты
        ///    вместе, иначе получился бы инвертированный диапазон End &lt; Start.
        /// </summary>
        private static Dictionary<(ErrorSpanKind Kind, int Start, int End), int> BuildShiftedBaselineSpans(
            List<ErrorSpan> baselineSpans, int insertStart, int insertionLength)
        {
            var expected = new Dictionary<(ErrorSpanKind Kind, int Start, int End), int>();
            foreach (var span in baselineSpans)
            {
                int shiftedStart = span.Start >= insertStart
                    ? span.Start + insertionLength
                    : span.Start;

                int shiftedEnd;
                if (span.Start == span.End)
                {
                    // MISSING — точка между токенами: она либо до вставки, либо
                    // после неё, и обе координаты должны совпадать.
                    shiftedEnd = shiftedStart;
                }
                else
                {
                    shiftedEnd = span.End > insertStart
                        ? span.End + insertionLength
                        : span.End;
                }

                var key = (span.Kind, shiftedStart, shiftedEnd);
                expected[key] = expected.TryGetValue(key, out int count) ? count + 1 : 1;
            }

            return expected;
        }

        /// <summary>
        /// Конечная позиция после вставки completion (с учётом переносов строк
        /// в самом completion).
        /// </summary>
        private static Point AdvancePoint(Point start, string inserted)
        {
            int row = start.Row;
            int column = start.Column;
            for (int i = 0; i < inserted.Length; i++)
            {
                if (inserted[i] == '\n')
                {
                    row++;
                    column = 0;
                }
                else
                {
                    column++;
                }
            }

            return new Point(row, column);
        }

        /// <summary>
        /// Проверяет, что добавленный диапазон разобрался в нормальные узлы,
        /// а не остался внутри ERROR/MISSING. Используется для wrapper-исключения:
        /// один общий ERROR может покрывать и старую ошибку, и новый валидный код.
        /// </summary>
        private static bool IsInsertedRangeParsedCleanly(Node root, int insertStart, int insertEnd)
        {
            if (insertEnd <= insertStart)
                return true;

            var node = root.GetDescendantForIndex(insertStart, insertEnd - 1);
            return node is not null
                && !node.IsError
                && !node.IsMissing
                && !node.HasError;
        }

        /// <summary>
        /// Собирает все узлы ERROR и MISSING дерева вместе с их спанами.
        /// Обходятся только поддеревья с HasError, чтобы не обходить чистый код.
        /// </summary>
        private static ErrorStats CollectErrors(Tree tree)
        {
            var stats = new ErrorStats();
            var root = tree.RootNode;
            if (!root.HasError)
                return stats;

            var stack = new Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node.IsError)
                {
                    stats.Errors++;
                    stats.Spans.Add(new ErrorSpan(
                        ErrorSpanKind.Error, node.StartIndex, node.EndIndex));
                }
                else if (node.IsMissing)
                {
                    stats.Missings++;
                    stats.Spans.Add(new ErrorSpan(
                        ErrorSpanKind.Missing, node.StartIndex, node.EndIndex));
                }

                // В поддереве без ошибок искать нечего.
                if (!node.HasError)
                    continue;

                var children = node.Children;
                for (int i = 0; i < children.Count; i++)
                    stack.Push(children[i]);
            }

            return stats;
        }

        private enum ErrorSpanKind
        {
            Error,
            Missing
        }

        private sealed class ErrorStats
        {
            public int Errors;
            public int Missings;
            public List<ErrorSpan> Spans { get; } = new();
        }

        private readonly struct ErrorSpan
        {
            public ErrorSpan(ErrorSpanKind kind, int start, int end)
            {
                Kind = kind;
                Start = start;
                End = end;
            }

            public ErrorSpanKind Kind { get; }
            public int Start { get; }
            public int End { get; }

            /// <summary>
            /// true, если спан целиком накрывает диапазон вставки.
            /// Для нулевого MISSING это возможно только на пустом диапазоне.
            /// </summary>
            public bool Covers(int rangeStart, int rangeEnd) =>
                Start <= rangeStart && End >= rangeEnd;
        }
    }
}

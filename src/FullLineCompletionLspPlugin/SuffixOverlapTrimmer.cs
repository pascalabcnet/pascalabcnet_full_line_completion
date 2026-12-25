using System;

namespace FullLineCompletionLspPlugin
{
    /// <summary>
    /// Убирает у completion хвост, который буквально совпадает с началом
    /// суффикса (текста уже стоящего после курсора). На середине строки модель
    /// часто повторяет готовые закрывающие токены: при вставке получается
    /// `if x=0 then then`, `a := 1;;`, `procedure P(x: integer););`,
    /// `var a,b: integer;: integer;`. Если такой хвост отрезать, вставка
    /// дополняет суффикс, а не дублирует его.
    ///
    /// Правила намеренно консервативные:
    ///  - сравниваем символы как есть (регистрозависимо);
    ///  - не отрезаем перекрытие, начинающееся внутри слова/числа
    ///    (например, `variable` + суффикс `able` не трогаем);
    ///  - полное совпадение completion с началом суффикса даёт пустую строку —
    ///    вызывающий код должен пропустить такой вариант.
    /// </summary>
    internal static class SuffixOverlapTrimmer
    {
        /// <summary>
        /// Возвращает completion без самого длинного хвоста, совпадающего с
        /// началом <paramref name="suffix"/>. Если совпадения нет — возвращает
        /// completion без изменений.
        /// </summary>
        public static string Trim(string completion, ReadOnlySpan<char> suffix)
        {
            if (string.IsNullOrEmpty(completion) || suffix.IsEmpty)
                return completion;

            int maxOverlap = Math.Min(completion.Length, suffix.Length);

            // Ищем самое длинное перекрытие: хвост completion длины overlap
            // должен совпасть с первыми overlap символами суффикса.
            for (int overlap = maxOverlap; overlap >= 1; overlap--)
            {
                int start = completion.Length - overlap;

                // Если перекрытие начинается с буквы/цифры/подчёркивания и перед
                // ним тоже часть слова, мы разрезали бы идентификатор или число
                // пополам. Такое совпадение — не дубль суффикса, оставляем как есть.
                // start == 0 разрешён: completion целиком повторяет начало суффикса
                // (такой пустой результат вызывающий код пропускает).
                if (start > 0 && IsWordCharacter(completion[start]))
                    continue;

                ReadOnlySpan<char> candidateTail = completion.AsSpan(start, overlap);
                if (candidateTail.SequenceEqual(suffix.Slice(0, overlap)))
                    return completion.Substring(0, start);
            }

            return completion;
        }

        private static bool IsWordCharacter(char c) =>
            char.IsLetterOrDigit(c) || c == '_';
    }
}

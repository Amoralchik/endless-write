using System;
using System.Collections.Generic;

namespace Endless
{
    /// <summary>How likely one key press is to have been meant as another.</summary>
    internal static class Typos
    {
        private static readonly string[] Keyboards = new string[]
        {
            "qwertyuiop[]", "asdfghjkl;'", "zxcvbnm,./", "",
            "йцукенгшщзхъ", "фывапролджэ", "ячсмитьбю.", "",
            "йцукенгшщзхї", "фівапролджє", "ячсмитьбю.", ""
        };
        private static readonly string[] SoundAlike = new string[]
        {
            "aeiouy", "ck", "cs", "sz", "gj", "vw", "dt", "bp", "fv", "qk",
            "ао", "еи", "еэ", "ыи", "яе", "сз", "дт", "бп", "вф", "гк", "жш", "шщ", "ьъ", "иі", "еє", "иї", "гґ"
        };
        private static readonly HashSet<int> Near = new HashSet<int>();
        private static readonly HashSet<int> Alike = new HashSet<int>();

        static Typos()
        {
            for (int r = 0; r < Keyboards.Length; r++)
                for (int c = 0; c < Keyboards[r].Length; c++)
                {
                    if (c + 1 < Keyboards[r].Length) Pair(Near, Keyboards[r][c], Keyboards[r][c + 1]);
                    // The row below sits half a key to the right.
                    if (r + 1 < Keyboards.Length)
                        for (int d = -1; d <= 0; d++)
                            if (c + d >= 0 && c + d < Keyboards[r + 1].Length) Pair(Near, Keyboards[r][c], Keyboards[r + 1][c + d]);
                }
            foreach (string set in SoundAlike)
                foreach (char a in set)
                    foreach (char b in set)
                        if (a != b) Pair(Alike, a, b);
        }

        private static void Pair(HashSet<int> set, char a, char b)
        {
            set.Add((a << 16) | b);
            set.Add((b << 16) | a);
        }

        internal const float Swap = 0.7f;

        internal static float Substitute(char typed, char meant)
        {
            if (typed == meant) return 0f;
            if (Plain(typed) == Plain(meant)) return 0.3f; // "fur" for "f\u00FCr"
            int key = (typed << 16) | meant;
            if (Alike.Contains(key)) return 0.7f;
            return Near.Contains(key) ? 0.75f : 1.1f;
        }

        /// <summary>Drops accents from Latin and Greek letters. In Cyrillic they make a different letter.</summary>
        private static char Plain(char c)
        {
            if (c < 0xC0 || c >= 0x400) return c;
            char plain;
            lock (Accents)
            {
                if (Accents.TryGetValue(c, out plain)) return plain;
                plain = c == '\u0142' ? 'l' : c == '\u00F8' ? 'o' : c == '\u0111' ? 'd' : c == '\u0131' ? 'i' : c.ToString().Normalize(System.Text.NormalizationForm.FormD)[0];
                Accents[c] = plain;
                return plain;
            }
        }
        private static readonly Dictionary<char, char> Accents = new Dictionary<char, char>();

        /// <summary>A letter that was meant but not typed. Doubled letters are the easiest to miss.</summary>
        internal static float Missing(char meant, char meantBefore)
        {
            return meant == meantBefore ? 0.45f : 0.8f;
        }

        internal static float Extra(char typed, char typedBefore)
        {
            return typed == typedBefore ? 0.45f : 0.9f;
        }

        /// <summary>Weighted distance between two whole keys, using the same costs as the tree search.</summary>
        internal static float Distance(string typed, string meant)
        {
            float[] beforePrevious = null;
            float[] previous = FirstRow(typed);
            for (int j = 0; j < meant.Length; j++)
            {
                float[] row = new float[typed.Length + 1];
                NextRow(typed, meant[j], j > 0 ? meant[j - 1] : '\0', previous, beforePrevious, row);
                beforePrevious = previous;
                previous = row;
            }
            return previous[typed.Length];
        }

        internal static float[] FirstRow(string typed)
        {
            float[] row = new float[typed.Length + 1];
            for (int i = 1; i < row.Length; i++) row[i] = row[i - 1] + Extra(typed[i - 1], i > 1 ? typed[i - 2] : '\0');
            return row;
        }

        internal static float NextRow(string typed, char meant, char meantBefore, float[] previous, float[] beforePrevious, float[] row)
        {
            row[0] = previous[0] + Missing(meant, meantBefore);
            float best = row[0];
            for (int i = 1; i <= typed.Length; i++)
            {
                char t = typed[i - 1];
                float cost = previous[i - 1];
                if (t != meant)
                {
                    float wrong = Substitute(t, meant);
                    if (i == 1) wrong += 0.25f; // The first letter is usually right.
                    cost += wrong;
                }
                cost = Math.Min(cost, previous[i] + Missing(meant, meantBefore));
                cost = Math.Min(cost, row[i - 1] + Extra(t, i > 1 ? typed[i - 2] : '\0'));
                if (beforePrevious != null && i > 1 && t == meantBefore && typed[i - 2] == meant && t != meant)
                    cost = Math.Min(cost, beforePrevious[i - 2] + Swap);
                row[i] = cost;
                if (cost < best) best = cost;
            }
            return best;
        }
    }
}

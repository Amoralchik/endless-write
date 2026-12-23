using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Endless
{
    /// <summary>
    /// Which words usually follow a word, in one language. Kept as one line of text per word and read when it is
    /// needed, so that it loads fast and stays small. Used from one thread only.
    /// </summary>
    internal sealed class Pairs
    {
        /// <summary>Stands for the beginning of a sentence.</summary>
        internal const string Start = "";
        private const string StartMark = ".";
        private const int Kept = 120;        // Followers remembered for each word.

        private readonly Dictionary<string, string> lines = new Dictionary<string, string>(StringComparer.Ordinal);
        private string cachedWord;
        private List<KeyValuePair<string, double>> cached;

        /// <summary>File format: "word count follower count follower count ...", the most common follower first.</summary>
        internal Pairs(string path)
        {
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                int space = line.IndexOf(' ');
                if (space <= 0 || line[0] == '#') continue;
                string word = line.Substring(0, space);
                lines[word == StartMark ? Start : word] = line.Substring(space + 1);
            }
        }

        internal int Count { get { return lines.Count; } }

        /// <summary>Words that follow, with their share from 0 to 1, or null when the word is not known.</summary>
        internal List<KeyValuePair<string, double>> After(string word)
        {
            word = word.Replace('\u2019', '\'').ToLowerInvariant();
            if (word == cachedWord) return cached;
            cachedWord = word;
            cached = null;
            string line;
            if (!lines.TryGetValue(word, out line)) return null;
            string[] parts = line.Split(' ');
            double total;
            if (!Double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out total) || total <= 0) return null;
            List<KeyValuePair<string, double>> found = new List<KeyValuePair<string, double>>();
            for (int i = 1; i + 1 < parts.Length; i += 2)
            {
                double count;
                if (Double.TryParse(parts[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out count)) found.Add(new KeyValuePair<string, double>(parts[i], count / total));
            }
            return cached = found;
        }

        /// <summary>
        /// The word right before the caret or before the word being typed. Start at the beginning of a sentence,
        /// null after a comma, a number or anything else that says little about the next word.
        /// </summary>
        internal static string Previous(string before)
        {
            string text = before.TrimEnd(' ');
            if (text.Length == 0) return Start;
            if (text.Length == before.Length) return null; // Part of something longer, such as "well-known".
            if (".!?\u2026".IndexOf(text[text.Length - 1]) >= 0) return Start;
            int from = text.Length;
            while (from > 0 && IsPart(text[from - 1])) from--;
            if (from == text.Length || (from > 0 && text[from - 1] != ' ' && "(\"\u201C\u00AB\u201E".IndexOf(text[from - 1]) < 0)) return null;
            string word = text.Substring(from).Trim('\'', '\u2019');
            return word.Length == 0 ? null : word;
        }

        private static bool IsPart(char c) { return Char.IsLetter(c) || c == '\'' || c == '\u2019'; }

        /// <summary>Counts which words follow each other in plain text, one sentence per line, and saves the common ones.</summary>
        /// <param name="next">Gives the next line, or null at the end.</param>
        /// <returns>The number of words that have followers.</returns>
        internal static int Build(Func<string> next, Vocabulary vocabulary, string target)
        {
            // Everything is compared in small letters, but shown the way the word list writes it.
            Dictionary<string, int> numbers = new Dictionary<string, int>(StringComparer.Ordinal);
            List<string> names = new List<string>();
            names.Add(StartMark);
            foreach (string word in vocabulary.ByFrequency())
            {
                string lower = word.ToLowerInvariant();
                if (numbers.ContainsKey(lower)) continue;
                numbers[lower] = names.Count;
                names.Add(word);
            }

            // One number for each pair. Not two halves of it: .NET would give thousands of pairs the same hash.
            Dictionary<long, int> counts = new Dictionary<long, int>();
            long size = names.Count;
            int[] totals = new int[names.Count];
            int limit = 5000000;
            string line;
            while ((line = next()) != null)
            {
                int previous = 0, i = 0;
                while (i < line.Length)
                {
                    char c = line[i];
                    if (!Char.IsLetter(c))
                    {
                        if (".!?\u2026".IndexOf(c) >= 0) previous = 0;
                        else if (c != ' ' && !(previous == 0 && (c == '-' || c == '"' || c == '\''))) previous = -1;
                        i++;
                        continue;
                    }
                    int from = i;
                    while (i < line.Length && IsPart(line[i])) i++;
                    int to = i;
                    while (line[to - 1] == '\'' || line[to - 1] == '\u2019') to--;
                    int word;
                    if (!numbers.TryGetValue(Plain(line, from, to), out word)) { previous = -1; continue; }
                    if (previous >= 0)
                    {
                        long pair = previous * size + word;
                        int count;
                        counts.TryGetValue(pair, out count);
                        counts[pair] = count + 1;
                        totals[previous]++;
                    }
                    previous = word;
                }
                if (counts.Count > limit)
                {
                    // Keeps the memory in bounds; the rare pairs would not be saved anyway.
                    Prune(counts);
                    limit = Math.Max(5000000, counts.Count + 2500000);
                }
            }

            List<KeyValuePair<int, int>>[] followers = new List<KeyValuePair<int, int>>[names.Count];
            foreach (KeyValuePair<long, int> pair in counts)
            {
                if (pair.Value < 3) continue;
                int previous = (int)(pair.Key / size);
                if (followers[previous] == null) followers[previous] = new List<KeyValuePair<int, int>>();
                followers[previous].Add(new KeyValuePair<int, int>((int)(pair.Key % size), pair.Value));
            }
            int saved = 0;
            using (StreamWriter output = new StreamWriter(target, false, new UTF8Encoding(false)))
                for (int previous = 0; previous < followers.Length; previous++)
                {
                    List<KeyValuePair<int, int>> list = followers[previous];
                    if (list == null) continue;
                    list.Sort(delegate(KeyValuePair<int, int> a, KeyValuePair<int, int> b) { int c = b.Value.CompareTo(a.Value); return c != 0 ? c : a.Key.CompareTo(b.Key); });
                    output.Write(names[previous].ToLowerInvariant() + " " + totals[previous].ToString(CultureInfo.InvariantCulture));
                    for (int i = 0; i < list.Count && i < Kept; i++) output.Write(" " + names[list[i].Key] + " " + list[i].Value.ToString(CultureInfo.InvariantCulture));
                    output.Write("\n");
                    saved++;
                }
            return saved;
        }

        private static string Plain(string line, int from, int to)
        {
            bool plain = true;
            for (int i = from; i < to && plain; i++) plain = (line[i] >= 'a' && line[i] <= 'z') || line[i] == '\'';
            string word = line.Substring(from, to - from);
            return plain ? word : word.Replace('\u2019', '\'').ToLowerInvariant();
        }

        private static void Prune(Dictionary<long, int> counts)
        {
            List<long> rare = new List<long>();
            foreach (KeyValuePair<long, int> pair in counts) if (pair.Value == 1) rare.Add(pair.Key);
            foreach (long pair in rare) counts.Remove(pair);
        }
    }
}

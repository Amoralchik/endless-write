using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Endless
{
    internal struct Match
    {
        internal string Word;
        internal double Frequency;   // log10 of the word's count
        internal float Cost;         // typing-mistake cost of the part already typed
        internal int Remaining;      // letters the word has beyond the part already typed
    }

    /// <summary>
    /// Words with frequencies in a prefix tree. One search finds completions, corrections and
    /// completions of a misspelled beginning ("definat" finds "definitely").
    /// </summary>
    internal sealed class Vocabulary
    {
        private const int Top = 6;

        private sealed class Node
        {
            internal char Letter;
            internal Node[] Children = None;
            internal int[] Words = NoWords;     // words ending here
            internal int[] Best = NoWords;      // most frequent words here or below
        }
        private static readonly Node[] None = new Node[0];
        private static readonly int[] NoWords = new int[0];

        private readonly List<string> words = new List<string>();
        private readonly List<double> frequencies = new List<double>();
        private readonly List<int> lengths = new List<int>();
        private readonly List<float[]> rows = new List<float[]>(); // Reused between searches, one per depth.
        private readonly HashSet<string> exact = new HashSet<string>(StringComparer.Ordinal);
        private readonly Node root;

        internal int Count { get { return words.Count; } }
        /// <summary>All counts together.</summary>
        internal readonly double Total;
        internal string Sample { get { return words.Count > 0 ? words[0] : ""; } }

        /// <summary>The same word with a plain apostrophe. Phones, Word and some keyboards write the curly one or the letter-like one.</summary>
        internal static string Plain(string word) { return word.Replace('\u2019', '\'').Replace('\u02BC', '\''); }

        /// <summary>Apostrophes and ё are often left out, so words are indexed without them.</summary>
        internal static string Key(string word)
        {
            StringBuilder key = new StringBuilder(word.Length);
            foreach (char c in word.ToLowerInvariant())
            {
                if (c == '\'' || c == '\u2019' || c == '\u02BC') continue;
                key.Append(c == 'ё' ? 'е' : c);
            }
            return key.ToString();
        }

        /// <summary>File format: one "word count" per line, any order.</summary>
        internal Vocabulary(string path)
        {
            List<KeyValuePair<string, int>> keys = new List<KeyValuePair<string, int>>();
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                int space = line.LastIndexOf(' ');
                double count;
                if (space <= 0 || line[0] == '#') continue;
                if (!Double.TryParse(line.Substring(space + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out count)) continue;
                string word = line.Substring(0, space).Trim();
                bool letters = word.Length > 0 && word.Length <= 40;
                foreach (char c in word) letters &= Char.IsLetter(c) || c == '\'';
                if (!letters || !exact.Add(word)) continue;
                keys.Add(new KeyValuePair<string, int>(Key(word), words.Count));
                words.Add(word);
                lengths.Add(Key(word).Length);
                frequencies.Add(Math.Log10(Math.Max(1, count)));
                Total += Math.Max(1, count);
            }
            keys.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return String.CompareOrdinal(a.Key, b.Key); });
            root = Build(keys, 0, keys.Count, 0, '\0');
        }

        private Node Build(List<KeyValuePair<string, int>> keys, int from, int to, int depth, char letter)
        {
            Node node = new Node();
            node.Letter = letter;
            List<int> here = new List<int>();
            while (from < to && keys[from].Key.Length == depth) here.Add(keys[from++].Value);
            if (here.Count > 0) node.Words = here.ToArray();

            List<int> best = new List<int>(here);
            List<Node> children = new List<Node>();
            while (from < to)
            {
                char c = keys[from].Key[depth];
                int end = from;
                while (end < to && keys[end].Key[depth] == c) end++;
                Node child = Build(keys, from, end, depth + 1, c);
                children.Add(child);
                best.AddRange(child.Best);
                from = end;
            }
            if (children.Count > 0) node.Children = children.ToArray();
            best.Sort(delegate(int a, int b) { return frequencies[b].CompareTo(frequencies[a]); });
            if (best.Count > Top) best.RemoveRange(Top, best.Count - Top);
            node.Best = best.ToArray();
            return node;
        }

        internal List<string> ByFrequency()
        {
            List<int> order = new List<int>();
            for (int i = 0; i < words.Count; i++) order.Add(i);
            order.Sort(delegate(int a, int b) { int c = frequencies[b].CompareTo(frequencies[a]); return c != 0 ? c : a.CompareTo(b); });
            return order.ConvertAll<string>(delegate(int i) { return words[i]; });
        }

        internal bool Contains(string word) { return exact.Contains(word); }

        /// <summary>Every candidate within the given mistake cost. A word can appear more than once.</summary>
        internal List<Match> Search(string typed, float maxCost)
        {
            List<Match> found = new List<Match>();
            string key = Key(typed);
            if (key.Length == 0) return found;
            rows.Clear();
            foreach (Node child in root.Children) Walk(child, '\0', key, 1, Typos.FirstRow(key), null, maxCost, found);
            return found;
        }

        private void Walk(Node node, char before, string key, int depth, float[] previous, float[] beforePrevious, float maxCost, List<Match> found)
        {
            while (rows.Count < depth) rows.Add(new float[key.Length + 1]);
            float[] row = rows[depth - 1];
            float best = Typos.NextRow(key, node.Letter, before, previous, beforePrevious, row);
            float cost = row[key.Length];
            if (cost <= maxCost)
            {
                foreach (int word in node.Words) Add(found, word, cost, 0);
                foreach (int word in node.Best) Add(found, word, cost, Math.Max(0, lengths[word] - depth));
            }
            // A swap can still recover one row later, so allow for it before giving up.
            if (Math.Min(best, Min(previous) + Typos.Swap) > maxCost) return;
            foreach (Node child in node.Children) Walk(child, node.Letter, key, depth + 1, row, previous, maxCost, found);
        }

        private static float Min(float[] row)
        {
            float best = row[0];
            foreach (float value in row) if (value < best) best = value;
            return best;
        }

        private void Add(List<Match> found, int word, float cost, int remaining)
        {
            Match match = new Match();
            match.Word = words[word];
            match.Frequency = frequencies[word];
            match.Cost = cost;
            match.Remaining = remaining;
            found.Add(match);
        }

        /// <summary>Lists come from texts of different sizes, so this measures against the most common word, set to 7.</summary>
        internal double Commonness(string word) { return exact.Contains(word) ? Scaled(FrequencyOf(word)) : 0; }

        /// <summary>Commonness of the most common word that starts like this.</summary>
        internal double BestStart(string start)
        {
            Node node = Walk(start);
            return node == null || node.Best.Length == 0 ? 0 : Scaled(frequencies[node.Best[0]]);
        }

        private double Scaled(double frequency) { return Math.Max(0.1, frequency - frequencies[root.Best[0]] + 7); }

        internal double FrequencyOf(string word)
        {
            // Only used for a handful of words at a time, so a tree walk is enough.
            Node node = Walk(word);
            if (node == null) return 0;
            foreach (int index in node.Words) if (words[index] == word) return frequencies[index];
            return 0;
        }

        private Node Walk(string start)
        {
            Node node = root;
            foreach (char c in Key(start))
            {
                Node next = null;
                foreach (Node child in node.Children) if (child.Letter == c) next = child;
                if (next == null) return null;
                node = next;
            }
            return node;
        }
    }
}

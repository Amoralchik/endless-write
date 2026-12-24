using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Endless
{
    internal enum FlawKind { Spelling, Layout, MixedUp, Comma }

    /// <summary>Something in a text that looks wrong, and what it could become.</summary>
    internal sealed class Flaw
    {
        internal FlawKind Kind;
        internal int Start;
        internal string Old = "";            // Empty for a missing comma.
        internal string[] Choices = new string[0];
        internal string[] Meant;             // For spelling: the choices as they are in the dictionary.
        internal int Chosen = -1;            // The choice that will be put in; -1 leaves the text alone.
        internal bool Picked;                // Chosen by the user rather than by us.
        internal int End { get { return Start + Old.Length; } }
        internal string Fresh { get { return Chosen < 0 ? Old : Choices[Chosen]; } }
    }

    /// <summary>
    /// Checks a whole text with the same rules that work at the caret. What is clear gets a choice right away;
    /// the rest is only pointed out. Uses the engine, so it belongs on the thread of the engine.
    /// </summary>
    internal sealed class Proofreader
    {
        private const int Look = 200;        // Rules look back this far, like while typing.
        private const string Endings = ".!?\u2026\n";

        private static readonly Regex Word = new Regex(@"(?:(?<=^|[\s(\[{""“«„*~>'])|(?<=\p{L}[-–—])|(?<=[–—]))\p{L}+(?:['’]\p{L}+)*(?=$|[\s.,!?;:)\]}""”»“*~'’…–—-])", RegexOptions.Compiled);
        // Code, addresses, mentions and emoji names are never text to correct.
        private static readonly Regex Fixed = new Regex(@"```.*?(?:```|$)|`[^`\n]+`|\b\w+://\S+|\bwww\.\S+|\S+@\S+\.\S+|(?<!\S)[@#/][\w.-]+|<[@#:]\S*>|:[\w+-]+:|\b[A-Za-z]:\\\S+", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex Site = new Regex(@"\b[\w-]+(?:\.[\w-]{2,})+(?:/\S*)?", RegexOptions.Compiled);

        private readonly Engine engine;
        private readonly Slips slips;
        private readonly Shortcuts shortcuts;
        private readonly Dictionary<string, Advice> asked = new Dictionary<string, Advice>(StringComparer.Ordinal); // For one text.

        internal Proofreader(Engine engine, Shortcuts shortcuts)
        {
            this.engine = engine;
            this.shortcuts = shortcuts;
            slips = new Slips(engine);
        }

        /// <param name="active">The keyboard layout in use, and its language.</param>
        /// <returns>In the order of the text, without overlaps.</returns>
        internal List<Flaw> Check(string text, Settings settings, List<Layout> layouts, IntPtr active, string language)
        {
            asked.Clear();
            List<Flaw> found = new List<Flaw>();
            bool[] skip = new bool[text.Length + 1];
            Cover(Fixed, text, skip);
            // Tabs and hard spaces separate words too. The length stays the same.
            string plain = text.Replace('\t', ' ').Replace('\u00A0', ' ').Replace('\r', '\n');
            if (settings.FixLayout && layouts.Count > 1) FindSlips(plain, skip, layouts, active, found);
            Cover(Site, text, skip);
            if (settings.FixMixups || settings.Punctuate) FindInContext(plain, skip, settings, found);
            FindMisspelled(plain, skip, language, found);
            found.Sort(delegate(Flaw a, Flaw b) { return a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Old.Length.CompareTo(b.Old.Length); });
            return found;
        }

        /// <summary>The text with everything that was chosen put in.</summary>
        internal static string Apply(string text, List<Flaw> flaws)
        {
            StringBuilder fresh = new StringBuilder();
            int at = 0;
            foreach (Flaw flaw in flaws)
            {
                fresh.Append(text, at, flaw.Start - at).Append(flaw.Fresh);
                at = flaw.End;
            }
            return fresh.Append(text, at, text.Length - at).ToString();
        }

        private static void Cover(Regex what, string text, bool[] skip)
        {
            foreach (System.Text.RegularExpressions.Match match in what.Matches(text))
                for (int i = match.Index; i < match.Index + match.Length; i++) skip[i] = true;
        }

        private static bool Free(List<Flaw> found, bool[] skip, int start, int end)
        {
            for (int i = start; i < end; i++) if (skip[i]) return false;
            if (start == end && skip[start] && start > 0 && skip[start - 1]) return false;
            foreach (Flaw flaw in found)
                if (start == end ? (flaw.Old.Length == 0 ? flaw.Start == start : flaw.Start < start && start < flaw.End) : flaw.Old.Length > 0 && flaw.Start < end && start < flaw.End) return false;
            return true;
        }

        /// <summary>The line up to here, as it was when the word had just been finished with a space.</summary>
        private static string Line(string text, int end)
        {
            int from = end == 0 ? 0 : text.LastIndexOf('\n', end - 1) + 1;
            if (end - from > Look)
            {
                int space = text.IndexOf(' ', end - Look);
                from = space < 0 || space >= end ? end - Look : space + 1;
            }
            return text.Substring(from, end - from) + " ";
        }

        // ---- Wrong keyboard layout ------------------------------------------------------------------

        private void FindSlips(string text, bool[] skip, List<Layout> layouts, IntPtr active, List<Flaw> found)
        {
            // From the end, because each answer reaches back over all the words of one slip.
            int end = text.Length;
            while (end > 0)
            {
                if (Char.IsWhiteSpace(text[end - 1])) { end--; continue; }
                Slip slip = null;
                if (!skip[end - 1])
                {
                    string line = Line(text, end);
                    slip = slips.Find(line, layouts, active);
                    foreach (Layout other in layouts) if (slip == null && other.Handle != active) slip = slips.Find(line, layouts, other.Handle);
                }
                if (slip != null && slip.Old.Length > 0 && Free(found, skip, end - slip.Old.Length, end))
                {
                    Flaw flaw = new Flaw();
                    flaw.Kind = FlawKind.Layout;
                    flaw.Start = end - slip.Old.Length;
                    flaw.Old = slip.Old;
                    flaw.Choices = slip.Fresh.ToArray();
                    // The key for "?" gives a comma on other layouts, but no text ends with one.
                    if (slip.Old.EndsWith("?") && (end == text.Length || text.IndexOf('\n', end) == end || text.Substring(end).Trim().Length == 0))
                        for (int i = 0; i < flaw.Choices.Length; i++) flaw.Choices[i] = flaw.Choices[i].TrimEnd(',') + "?";
                    flaw.Chosen = 0;
                    found.Add(flaw);
                    end = flaw.Start;
                }
                else while (end > 0 && !Char.IsWhiteSpace(text[end - 1])) end--;
            }
        }

        // ---- Mixed-up words and commas --------------------------------------------------------------

        private void FindInContext(string text, bool[] skip, Settings settings, List<Flaw> found)
        {
            foreach (System.Text.RegularExpressions.Match word in Word.Matches(text))
            {
                int end = word.Index + word.Length;
                char next = end < text.Length ? text[end] : '\n';
                if (next == '-') continue;
                string line = Line(text, end);
                if (settings.FixMixups)
                {
                    Mark mark = Mixups.Advise(line, engine.Exists);
                    if (mark != null) AddMixup(mark, end, next == ' ', skip, found);
                }
                // A joining word without anything after it joins nothing.
                if (settings.Punctuate && next == ' ')
                {
                    Mark mark = Punctuation.Advise(line);
                    if (mark == null || mark.EndsSentence) continue;
                    Flaw flaw = new Flaw();
                    flaw.Kind = FlawKind.Comma;
                    flaw.Start = end - mark.Key.Length + mark.Key.IndexOf(' ');
                    flaw.Choices = new string[] { "," };
                    if (mark.Certain) flaw.Chosen = 0;
                    if (Free(found, skip, flaw.Start, flaw.Start)) found.Add(flaw);
                }
            }
        }

        private static void AddMixup(Mark mark, int end, bool goesOn, bool[] skip, List<Flaw> found)
        {
            // The words after the wrong one only gave it away.
            string old = mark.Key, fresh = mark.Shown;
            int start = end - old.Length;
            while (true)
            {
                int a = old.LastIndexOf(' '), b = fresh.LastIndexOf(' ');
                if (a < 1 || b < 1 || old.Substring(a) != fresh.Substring(b)) break;
                old = old.Substring(0, a);
                fresh = fresh.Substring(0, b);
            }
            // "It was better then." is fine.
            if (old == mark.Key && !goesOn && fresh.StartsWith("th", StringComparison.OrdinalIgnoreCase)) return;
            if (!Free(found, skip, start, start + old.Length)) return;
            Flaw flaw = new Flaw();
            flaw.Kind = FlawKind.MixedUp;
            flaw.Start = start;
            flaw.Old = old;
            flaw.Choices = new string[] { fresh };
            flaw.Chosen = 0;
            found.Add(flaw);
        }

        // ---- Spelling -------------------------------------------------------------------------------

        private void FindMisspelled(string text, bool[] skip, string language, List<Flaw> found)
        {
            string whole = Cyrillic(text, null) ?? (language == "uk" || language == "ru" ? language : null);
            int sentence = -1;
            string here = null;
            foreach (System.Text.RegularExpressions.Match match in Word.Matches(text))
            {
                string word = match.Value;
                int end = match.Index + match.Length;
                if (!Free(found, skip, match.Index, end) || shortcuts.Find(word) != null) continue;
                // Short words in capitals may stand for anything.
                if (word.Length > 1 && word.Length <= 5 && word == word.ToUpperInvariant()) continue;
                string code = language;
                bool cyrillic = word[0] >= '\u0400' && word[0] <= '\u052F';
                if (cyrillic)
                {
                    int from = match.Index == 0 ? 0 : text.LastIndexOfAny(Endings.ToCharArray(), match.Index - 1) + 1;
                    if (from != sentence)
                    {
                        sentence = from;
                        int to = text.IndexOfAny(Endings.ToCharArray(), end);
                        here = Cyrillic(text.Substring(from, (to < 0 ? text.Length : to) - from), whole);
                    }
                    code = here ?? language;
                }
                string line = Line(text, end), before = line.Substring(0, line.Length - word.Length - 1);
                Advice advice = Ask(word, true, code, Pairs.Previous(before));
                if (!advice.Misspelled) continue;
                // People mix the two, and a word of the other one is no mistake.
                if (cyrillic && (engine.Exists(word.ToLowerInvariant(), "ru") || engine.Exists(word.ToLowerInvariant(), "uk"))) continue;
                // Better to miss a mistake than to turn somebody's name or city into another one.
                if (Name(word, before) && !(advice.Certain && Char.IsUpper(advice.Originals[0][0]))) continue;
                bool part = before.EndsWith("-") || (end < text.Length && text[end] == '-');
                if (part && word.Length < 4) continue;

                List<string> choices = new List<string>(advice.Words), meant = new List<string>(advice.Originals);
                if (!advice.Certain)
                {
                    // The end of the word may be missing as well: "tommor".
                    Advice longer = Ask(word, false, code, Pairs.Previous(before));
                    for (int i = 0; i < longer.Words.Count; i++)
                    {
                        if (choices.Contains(longer.Words[i])) continue;
                        // A much more common word is the better guess, also when more of it is missing.
                        bool first = i == 0 && choices.Count > 0 && engine.Commonness(longer.Originals[i], null) > engine.Commonness(meant[0], null) + 0.5;
                        choices.Insert(first ? 0 : choices.Count, longer.Words[i]);
                        meant.Insert(first ? 0 : meant.Count, longer.Originals[i]);
                    }
                }
                Flaw flaw = new Flaw();
                flaw.Start = match.Index;
                flaw.Old = word;
                flaw.Choices = choices.ToArray();
                flaw.Meant = meant.ToArray();
                if (advice.Certain && !part && flaw.Choices.Length > 0) flaw.Chosen = 0;
                found.Add(flaw);
            }
        }

        private Advice Ask(string word, bool finished, string code, string previous)
        {
            string key = word + (finished ? " " : "|") + code + " " + previous;
            Advice advice;
            if (!asked.TryGetValue(key, out advice)) asked[key] = advice = engine.Advise(word, finished, code, previous);
            return advice;
        }

        /// <summary>A capital in the middle of a sentence.</summary>
        private static bool Name(string word, string before)
        {
            string text = before.TrimEnd(' ', '"', '\'', '(', '*', '\u00AB', '\u201C', '\u201E');
            return Char.IsUpper(word[0]) && text.Length > 0 && Endings.IndexOf(text[text.Length - 1]) < 0;
        }

        /// <summary>Whether a text looks Russian or Ukrainian. The keyboard may be on another layout by now.</summary>
        private string Cyrillic(string text, string otherwise)
        {
            int balance = 0;
            foreach (System.Text.RegularExpressions.Match match in Word.Matches(text))
            {
                string word = match.Value.ToLowerInvariant();
                if (word[0] < '\u0400' || word[0] > '\u052F') continue;
                if (word.IndexOfAny("іїєґ".ToCharArray()) >= 0) balance += 2;
                else if (word.IndexOfAny("ыэёъ".ToCharArray()) >= 0) balance -= 2;
                else balance += (engine.Exists(word, "uk") ? 1 : 0) - (engine.Exists(word, "ru") ? 1 : 0);
            }
            return balance > 0 ? "uk" : balance < 0 ? "ru" : otherwise;
        }
    }
}

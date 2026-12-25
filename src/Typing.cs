using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Endless
{
    /// <summary>What can be replaced right now: the text just before the caret, and what it consists of.</summary>
    internal sealed class Snapshot
    {
        internal int Version, Epoch;
        internal bool Known, AfterFocus;
        /// <summary>The word was just put there by us: only its punctuation is left to look at.</summary>
        internal bool SpellingDone = false;
        internal string Line;
        /// <summary>There are letters right after the caret.</summary>
        internal bool InsideWord;
        /// <summary>Word under the caret, or the previous word when it was just finished. Null when there is nothing to do.</summary>
        internal string Word;
        /// <summary>Text between the end of Word and the caret.</summary>
        internal string Trailing;
        /// <summary>The finished word before the one being started ("becuse o|").</summary>
        internal string EarlierWord, EarlierTrailing;
        /// <summary>This much of the start of Line is the user's own saved text, or before it. Nothing in there needs fixing.</summary>
        internal int Settled;
        /// <summary>Whether this text before the caret was all typed by hand.</summary>
        internal bool Typed(string text) { return text.Length <= Line.Length - Settled; }
        internal bool Finished { get { return Trailing.Length > 0; } }
    }

    /// <summary>Text the user typed, for Phrases or for counting unknown words.</summary>
    internal sealed class Lesson
    {
        internal string Text;
        /// <summary>Where the new part starts. What is before it was handed over already.</summary>
        internal int From;
        internal int Epoch;
        internal IntPtr Layout;
        /// <summary>Only for counting words that no list knows, see RepeatedWords. Not for Phrases.</summary>
        internal bool Counting;
    }

    /// <summary>
    /// Follows the text in front of the caret from key presses alone, so it works in every app.
    /// When the caret jumps (click, arrows, paste) it admits it does not know, until told.
    /// Used from the keyboard thread only.
    /// </summary>
    internal sealed class Typing
    {
        private const int MaxLine = 200;
        private const string Before = @"(?:^|(?<=[\s(\[{""“«„*~>'])|(?<=\p{L}[-–—])|(?<=[–—]))";
        private const string Letters = @"(\p{L}+(?:['’]\p{L}*)*)";
        private static readonly Regex Current = new Regex(Before + Letters + "$", RegexOptions.Compiled);
        private static readonly Regex Finished = new Regex(Before + Letters + @"([.,!?;:)]? )$", RegexOptions.Compiled);
        private static readonly Regex Earlier = new Regex(Before + Letters + @"([.,!?;:)]? \p{L}?)$", RegexOptions.Compiled);

        private readonly StringBuilder line = new StringBuilder();
        private bool known, afterFocus, insideWord;
        private int epoch, settled;
        private int own, taught, counted;    // Where the text typed by hand starts, and how much of it Teach and Count have handed over.

        internal int Version { get; private set; }
        internal int Epoch { get { return epoch; } }
        internal bool Idle { get { return line.Length == 0; } }

        internal void Reset(bool isKnown, bool fromFocus)
        {
            line.Length = 0;
            known = isKnown;
            afterFocus = fromFocus;
            insideWord = false;
            settled = own = taught = counted = 0;
            epoch++;
            Version++;
        }

        internal void Type(char c)
        {
            Version++;
            if (Char.IsWhiteSpace(c))
            {
                // Whatever came before, a new word starts here.
                if (!known) line.Length = 0;
                known = true;
                insideWord = false;
                c = ' ';
            }
            line.Append(c);
            if (line.Length <= MaxLine) return;
            int gone = line.Length - MaxLine;
            settled = Math.Max(0, settled - gone);
            own = Math.Max(0, own - gone);
            taught = Math.Max(0, taught - gone);
            counted = Math.Max(0, counted - gone);
            line.Remove(0, line.Length - MaxLine);
        }

        internal void Backspace()
        {
            if (line.Length == 0) { Reset(false, false); return; }
            Version++;
            line.Length--;
            Shorten();
        }

        /// <summary>Everything up to here stays as it is.</summary>
        internal void Settle() { settled = own = taught = counted = line.Length; }

        private void Shorten()
        {
            settled = Math.Min(settled, line.Length);
            own = Math.Min(own, line.Length);
            taught = Math.Min(taught, line.Length);
            counted = Math.Min(counted, line.Length);
        }

        /// <summary>So much is waiting that the start would soon be lost, and a word was just finished.</summary>
        internal bool Full { get { return line.Length - taught >= MaxLine / 2 && line[line.Length - 1] == ' '; } }

        /// <summary>What was typed by hand since the last time. Null when there is nothing.</summary>
        /// <param name="done">The text ends here, so its last word is whole.</param>
        /// <param name="going">The user is still typing, and may yet correct the last word.</param>
        internal Lesson Teach(bool done, bool going) { return HandOver(ref taught, done, going); }

        /// <summary>The same for counting words. Kept apart, because that is asked for after every word.</summary>
        internal Lesson Count(bool done, bool going)
        {
            Lesson lesson = HandOver(ref counted, done, going);
            if (lesson != null) lesson.Counting = true;
            return lesson;
        }

        private Lesson HandOver(ref int given, bool done, bool going)
        {
            if (!known) return null;
            string text = line.ToString();
            int end = text.Length;
            if (going) end = text.TrimEnd(' ').Length;
            if (!done) while (end > 0 && text[end - 1] != ' ') end--;
            // Typed right after a word that was there before: the rest of that word is no word.
            while (own > 0 && own < end && text[own - 1] != ' ') own++;
            int from = Math.Max(own, given);
            if (from >= end) return null;
            given = end;
            Lesson lesson = new Lesson();
            lesson.Text = text.Substring(own, end - own);
            lesson.From = from - own;
            lesson.Epoch = epoch;
            return lesson;
        }

        internal void Replace(string old, string fresh)
        {
            Version++;
            line.Length = Math.Max(0, line.Length - old.Length);
            Shorten();
            line.Append(fresh);
        }

        internal bool EndsWith(string text)
        {
            return line.Length >= text.Length && line.ToString(line.Length - text.Length, text.Length) == text;
        }

        /// <summary>The app told us what is before the caret. Ignored if the caret has jumped again since.</summary>
        internal void Learn(int forEpoch, string textBefore, bool letterAfter)
        {
            if (forEpoch != epoch || known) return;
            line.Insert(0, textBefore);
            own = taught = counted = textBefore.Length;
            known = true;
            insideWord = letterAfter;
            Version++;
        }

        internal Snapshot Take()
        {
            Snapshot s = new Snapshot();
            s.Version = Version;
            s.Epoch = epoch;
            s.Known = known;
            s.AfterFocus = afterFocus;
            s.Line = line.ToString();
            s.Trailing = "";
            s.InsideWord = insideWord;
            s.Settled = settled;
            if (insideWord || s.Line.Length == 0) return s;

            System.Text.RegularExpressions.Match match = Current.Match(s.Line);
            if (match.Success && Usable(match.Groups[1]))
            {
                s.Word = match.Groups[1].Value;
                if (s.Word.Length == 1)
                {
                    match = Earlier.Match(s.Line);
                    if (match.Success && Usable(match.Groups[1]))
                    {
                        s.EarlierWord = match.Groups[1].Value;
                        s.EarlierTrailing = match.Groups[2].Value;
                    }
                }
                return s;
            }
            match = Finished.Match(s.Line);
            if (match.Success && Usable(match.Groups[1]))
            {
                s.Word = match.Groups[1].Value;
                s.Trailing = match.Groups[2].Value;
            }
            return s;
        }

        private bool Usable(Group word) { return word.Index >= settled && !MixedCase(word.Value); }

        /// <summary>camelCase and the like are names, not words.</summary>
        private static bool MixedCase(string word)
        {
            for (int i = 1; i < word.Length; i++)
                if (Char.IsUpper(word[i]) && Char.IsLower(word[i - 1])) return true;
            return false;
        }
    }
}

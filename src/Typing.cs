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
        internal bool Finished { get { return Trailing.Length > 0; } }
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
        private int epoch;

        internal int Version { get; private set; }
        internal bool Idle { get { return line.Length == 0; } }

        internal void Reset(bool isKnown, bool fromFocus)
        {
            line.Length = 0;
            known = isKnown;
            afterFocus = fromFocus;
            insideWord = false;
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
            if (line.Length > MaxLine) line.Remove(0, line.Length - MaxLine);
        }

        internal void Backspace()
        {
            if (line.Length == 0) { Reset(false, false); return; }
            Version++;
            line.Length--;
        }

        internal void Replace(string old, string fresh)
        {
            Version++;
            line.Length = Math.Max(0, line.Length - old.Length);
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
            if (insideWord || s.Line.Length == 0) return s;

            System.Text.RegularExpressions.Match match = Current.Match(s.Line);
            if (match.Success && !MixedCase(match.Groups[1].Value))
            {
                s.Word = match.Groups[1].Value;
                if (s.Word.Length == 1)
                {
                    match = Earlier.Match(s.Line);
                    if (match.Success && !MixedCase(match.Groups[1].Value))
                    {
                        s.EarlierWord = match.Groups[1].Value;
                        s.EarlierTrailing = match.Groups[2].Value;
                    }
                }
                return s;
            }
            match = Finished.Match(s.Line);
            if (match.Success && !MixedCase(match.Groups[1].Value))
            {
                s.Word = match.Groups[1].Value;
                s.Trailing = match.Groups[2].Value;
            }
            return s;
        }

        /// <summary>camelCase and the like are names, not words.</summary>
        private static bool MixedCase(string word)
        {
            for (int i = 1; i < word.Length; i++)
                if (Char.IsUpper(word[i]) && Char.IsLower(word[i - 1])) return true;
            return false;
        }
    }
}

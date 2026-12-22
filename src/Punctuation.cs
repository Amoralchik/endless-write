using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Endless
{
    /// <summary>A punctuation fix for the text right before the caret.</summary>
    internal sealed class Mark
    {
        internal string Old, Fresh;
        /// <summary>What the user sees, and what is remembered when they refuse it.</summary>
        internal string Shown, Key;
        internal bool Certain;
        /// <summary>Asked for with a double space, so it is applied at once.</summary>
        internal bool EndsSentence;
    }

    /// <summary>
    /// Commas before joining words, and a double space that ends the sentence. Only rules that hold without
    /// understanding the sentence: a missing comma is better than a wrong one.
    /// </summary>
    internal static class Punctuation
    {
        private sealed class Rule
        {
            internal bool Certain;
            internal HashSet<string> NotAfter;
        }

        private const string Joiners = "и а но или да не ни ну как что чтобы если і й та але або чи ні як що щоб якщо бо and or but not if ";
        private const string Small = "в во на за по с со о об про до от из у к для при без через над под із з зі від під біля перед между між ";
        private const string People = "я ты вы он она оно они мы это ти ви він вона воно вони ми це вот ось уже вже ";

        private static readonly Dictionary<string, Rule> Rules = new Dictionary<string, Rule>(StringComparer.Ordinal);
        private static readonly Regex Which = new Regex("^(?:котор(?:ый|ая|ое|ые|ого|ой|ому|ую|ым|ом|ых|ыми)|як(?:ий|а|е|і|ого|ої|ому|у|им|ою|их|ими))$", RegexOptions.Compiled);
        private static readonly Regex Comma = new Regex(@"^(.*[\p{L}\d)])( \p{L}?)$", RegexOptions.Compiled);
        private static readonly Regex DoubleSpace = new Regex(@"[\p{L}\d]+[)""»”]?  $", RegexOptions.Compiled);
        private static readonly Regex Question = new Regex(
            @"^\W*(?:(?:and|but|so|ok|а|и|і|й|ну|но|але) )?(?:" +
            @"(?:how|what|where|when|why|who) (?:is|are|am|was|were|do|does|did|can|could|will|would|should|have|has)|(?:how|what|where|who)'?s|why|" +
            @"(?:do|does|did|are|is|am|can|could|would|will|have|has|should) (?:i|you|he|she|it|we|they|this|that|there)|" +
            @"почему|зачем|сколько|куда|откуда|где|разве|неужели|как дела|как ты|" +
            @"чому|навіщо|скільки|куди|звідки|де|чи|хіба|невже|як справи|як ти)(?!\w)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static Punctuation()
        {
            Add("но але зато проте бо", true, Joiners);
            Add("чтобы щоб", true, Joiners + "того тем лишь только вместо так лише тільки замість");
            Add("что що", false, Joiners + Small + People + "потому тому так кто хто бы би почти мало хоть только лишь майже");
            Add("а", false, Joiners + Small + "буква класс группа витамин вариант план літера клас група вітамін варіант");
            Add("если якщо хотя хоча", false, Joiners + "даже только лишь вот то навіть тільки лише ось");
            Add("который який", false, Joiners + Small + People);
            Add("потому_что тому_що", true, Joiners + "только лишь именно просто может наверное тільки лише саме просто може мабуть");
            Add("так_как", false, Joiners + People + "именно");
            const string notBut = "and or nothing anything everything everyone everybody anyone nobody one none all who last else yes";
            Add("but_i but_i'm but_he but_he's but_she but_she's but_we but_we're but_they but_they're but_it's but_that's but_i'll but_i've but_i'd", true, notBut);
            Add("but_you but_it but_there but_there's but_you're", false, notBut);
            Add("so_i so_i'm so_i'll so_he so_she so_we so_they so_you so_it's", false, "and or not just if but even why do think hope say said ever or is was");
        }

        private static void Add(string words, bool certain, string notAfter)
        {
            Rule rule = new Rule();
            rule.Certain = certain;
            rule.NotAfter = new HashSet<string>(notAfter.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
            foreach (string word in words.Split(' ')) Rules[word.Replace('_', ' ')] = rule;
        }

        /// <returns>Null when there is nothing to fix.</returns>
        internal static Mark Advise(string line)
        {
            return EndSentence(line) ?? MissingComma(line);
        }

        private static Mark EndSentence(string line)
        {
            System.Text.RegularExpressions.Match match = DoubleSpace.Match(line);
            if (!match.Success) return null;
            string sentence = line.Substring(line.LastIndexOfAny(".!?\u2026\n".ToCharArray()) + 1).Replace('\u2019', '\'');
            Mark mark = new Mark();
            mark.Old = mark.Key = match.Value;
            mark.Fresh = match.Value.TrimEnd() + (Question.IsMatch(sentence) ? "? " : ". ");
            mark.Shown = mark.Fresh.TrimEnd();
            mark.Certain = mark.EndsSentence = true;
            return mark;
        }

        private static Mark MissingComma(string line)
        {
            System.Text.RegularExpressions.Match match = Comma.Match(line);
            if (!match.Success) return null;
            string[] words = match.Groups[1].Value.Split(' ');
            int count = words.Length;
            Rule rule;
            string joiner = null;
            if (count >= 3 && Rules.TryGetValue(Plain(words[count - 2] + " " + words[count - 1]), out rule))
                joiner = words[count - 2] + " " + words[count - 1];
            else if (count >= 2)
            {
                string last = Plain(words[count - 1]);
                if (!Rules.TryGetValue(last, out rule) && Which.IsMatch(last)) rule = Rules["который"];
                if (rule != null) joiner = words[count - 1];
            }
            else return null;
            if (joiner == null) return null;

            string previous = words[count - (joiner.IndexOf(' ') < 0 ? 2 : 3)];
            if (previous.Length == 0 || !(Char.IsLetterOrDigit(previous[previous.Length - 1]) || previous.EndsWith(")"))) return null;
            if (rule.NotAfter.Contains(Plain(previous))) return null;
            // A capital starts a sentence or a name, unless everything is in capitals.
            if (Char.IsUpper(joiner[0]) && previous != previous.ToUpperInvariant()) return null;

            Mark mark = new Mark();
            mark.Key = previous + " " + joiner;
            mark.Shown = previous + ", " + joiner;
            mark.Old = mark.Key + match.Groups[2].Value;
            mark.Fresh = mark.Shown + match.Groups[2].Value;
            mark.Certain = rule.Certain;
            return mark;
        }

        private static string Plain(string word) { return word.Replace('\u2019', '\'').ToLowerInvariant(); }
    }
}

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Endless
{
    /// <summary>
    /// Real words in the wrong place: "your welcome", "better then me", "он хочет учится". Like the commas, only cases
    /// that are clear from the words next to them, and never applied without asking: a missing fix is better than a wrong one.
    /// </summary>
    internal static class Mixups
    {
        private sealed class Rule
        {
            internal string Language;
            internal Regex Wrong;                 // The group "bad" is replaced; the match ends at the end of the text.
            internal Regex Unless;                // Looked for in the sentence before the match; may be null.
            internal Func<string, string> Fix;    // Gets the bad words in small letters. Null when there is nothing to fix.
            internal bool KnownNext;              // The last word has to be in the word list: "a" is a word in many languages.
            internal bool MustExist;              // The new word has to be in the word list.
        }

        private static readonly List<Rule> Rules = new List<Rule>();
        private static readonly Regex Ending = new Regex(@"^(.*[\p{L}])( \p{L}?)$", RegexOptions.Compiled);

        // ---- English

        private const string Clause = "not|gonna|going|trying|getting|doing|making|coming|kidding|joking|lying|just|always|never|still|already|the|an?|so|too";
        private const string Comparative = "better|worse|bigger|smaller|older|younger|faster|slower|easier|harder|higher|lower|longer|shorter|taller|stronger|weaker|cheaper|larger|greater|smarter|richer|nicer|earlier|(?:more|less) [a-z]+";
        private static readonly Dictionary<string, string> Present = new Dictionary<string, string>(StringComparer.Ordinal);

        // ---- Russian

        // Words that are followed by an infinitive. Without "может", which also means "maybe": "может получится" is right.
        private const string Modal = "надо|нужно|можно|нельзя|пора|хочу|хочешь|хочет|хотим|хотите|хотят|хотел|хотела|хотели|хочется|могу|можешь|можем|можете|могут|мог|могла|могли|смог|смогла|смогли|смогу|сможет|сможешь|" +
            "буду|будешь|будет|будем|будете|будут|должен|должна|должно|должны|начал|начала|начали|перестал|перестала|перестань|решил|решила|решили|пытаюсь|пытается|пытался|пыталась|люблю|любит|любишь|умею|умеет|собираюсь|собирается|давай|давайте|стал|стала|стали|готов|готова|готовы|рад|рада|лень";
        private const string Between = "(?:(?:не|тебе|мне|ему|ей|нам|вам|им|там|тут|здесь|сейчас|просто|больше|всегда|ещё|еще|сегодня|завтра) ){0,2}";

        static Mixups()
        {
            foreach (string pair in ("went:go saw:see came:come took:take gave:give knew:know thought:think told:tell said:say made:make found:find bought:buy had:have heard:hear " +
                "understood:understand wrote:write forgot:forget got:get did:do ate:eat spoke:speak brought:bring").Split(' ')) Present[pair.Substring(0, pair.IndexOf(':'))] = pair.Substring(pair.IndexOf(':') + 1);

            Add("en", "(?<bad>your) (?:" + Clause + "|supposed|sorry|sure)", "you're");
            Add("en", "^(?<bad>your) welcome", "you're");
            Add("en", "(?:think |yeah |yes |maybe |guess |hope )(?<bad>your) (?:right|wrong)", "you're");
            Add("en", "(?<bad>you're) (?:own|name|phone|computer|account|password|email|job|house|car|opinion|hair|face|message|brother|sister|mom|dad)", "your");
            Add("en", "(?<bad>its) (?:" + Clause + "|been|okay|ok|fine|really|because|(?:im)?possible to|me|my|your|you)", "it's");
            Add("en", "(?<bad>it's) own", "its");
            Add("en", "(?<bad>their) (?:is|are|was|were|isn't|aren't|wasn't|weren't)", "there");
            Add("en", "(?<bad>their) (?:" + Clause + ")", "they're");
            Add("en", "(?<bad>there|they're) own", "their");
            Add("en", "(?<bad>whose) (?:going|coming|there)", "who's");
            Add("en", "(?<bad>who's) (?:fault|idea|turn|phone|car|house)", "whose");

            Add("en", "(?:is|are|was|were|am|be|i'm|you're|he's|she's|it's|that's|we're|they're|much|way|even|far) (?:" + Comparative + ") (?<bad>then)", "than").Unless = Word("if|when|once|until|and");
            Add("en", "(?:" + Comparative + ") (?<bad>then) (?:me|him|us|them|ever|usual|expected|anyone|anything|everyone|nothing|most|before)", "than").Unless = Word("if|when|once|until|and");
            Add("en", "(?:more|less|rather|other) (?<bad>then) (?:a|an|the|one|two|three|ten|half|enough|that|this|just|my|your|me)", "than").Unless = Word("if|when|once|until|and");
            Add("en", "(?:and|but|since|until|back) (?<bad>than)", "then").Unless = Word("more|less|rather|other|[a-z]+er");
            Add("en", "^(?<bad>than) (?:i|you|he|she|it|we|they)", "then");

            Add("en", "(?:could|should|would|must|might|couldn't|shouldn't|wouldn't) (?<bad>of) (?!course)[a-z']+", "have");
            Add("en", "(?:way|it's|that's|its|you're|i'm|he's|she's|are|was) (?<bad>to) (?:much|many|late|early|hard|big|small|expensive|difficult|tired|old|young|bad|good)", "too");
            Add("en", "(?:to|will|don't|gonna|can't|won't|didn't|would|might|could|i'll|you'll|we'll) (?<bad>loose) (?:my|the|your|it|his|her|our|their|weight|everything|hope|money|this|a|to|you|me)", "lose");
            Add("en", "(?:didn't|doesn't|don't|did (?:i|you|he|she|it|we|they)) (?<bad>" + String.Join("|", new List<string>(Present.Keys).ToArray()) + ")", delegate(string bad) { return Present[bad]; });
            // By sound, as far as spelling shows it: "a user" and "an hour" are right.
            Add("en", "(?<bad>a) (?!one|once|uni(?!n)|us[aeiu]|ut[ei]|eu|ew|ur[an]|ubi|(?:and|are|above|along|also|about|into|after|again|around|exists|upon|under|over|only|even|ever|always|already|instead|if|else)$|i'|all$)[aeiou][a-z]{2,}", "an", "[b-hj-z]|vitamin|plan|grade|option|type|class").KnownNext = true;
            Add("en", "(?<bad>an) (?:[bcdfgjklpqtvwyz][a-z]*[aeiou][a-z]+|(?:user|uni(?!n)[a-z]+|useful|one))", "a", null).KnownNext = true;

            Add("ru", "(?:" + Modal + ") " + Between + @"(?<bad>\p{L}{2,}тся)", delegate(string bad) { return bad.Substring(0, bad.Length - 3) + "ться"; }).MustExist = true;
            Add("ru", @"(?:он|она|оно|кто|никто) (?:не |тоже |всегда |уже )?(?<bad>\p{L}{2,}[еиё]ться)", Personal, Modal + "|может|чтобы|как|где|куда|зачем|чем|пусть|бы").MustExist = true;
            Add("ru", @"они (?:не |тоже |всегда |уже )?(?<bad>\p{L}{2,}[уюая]ться)", Personal, Modal + "|может|чтобы|как|где|куда|зачем|чем|пусть|бы").MustExist = true;
            Add("ru", "(?:мне|тебе|ему|ей|нам|вам|им|это|всё|все) (?:не |очень |так |тоже |больше |всегда )?(?<bad>нравиться)", Personal, Modal + "|может|чтобы|начинает|как|чем");
            Add("ru", "(?:хочу|хочешь|хочет|хотим|хотите|хотят|хотел|хотела|хотели|надо|нужно|прошу|просил|просила|того) (?<bad>что бы)(?! ни)", "чтобы");
            Add("ru", "в (?<bad>течении) (?:дня|недели|месяца|года|часа|минуты|суток|времени|всего|всей|нескольких|двух|трёх|трех|этого|этой|этих)", "течение");
            Add("ru", "(?<bad>(?:кто|что|как|где|куда|когда|какой|какая|какое|какие|какую|чем|кого|кому|чего) (?:нибудь|либо))", Hyphen);
            Add("ru", "(?<bad>(?:где|куда|какой|какая|какое|какие|какую|кто|кого|кому) то)", Hyphen).Unless = Word("не|ни");
            Add("ru", "(?<bad>из за|во первых|во вторых)", Hyphen);
            Add("ru", "(?<bad>вс[её] таки)", delegate { return "всё-таки"; });

            Add("uk", "(?<bad>будь (?:який|яка|яке|які|якого|якої|якому|якій|яку|яким|якою|яких|хто|коли))", Hyphen);
            Add("uk", "(?<bad>(?:хто|що|де|як|який|яка|яке|які|коли|куди) небудь)", Hyphen);
            Add("uk", "(?<bad>по (?:перше|друге|третє))", Hyphen);
            Add("uk", "(?<bad>будь-ласка)", "будь ласка");
            Add("uk", "(?<bad>на протязі) (?:дня|тижня|місяця|року|години|доби|часу|всього|всієї|кількох|двох|трьох|цього)", "протягом");
        }

        private static string Personal(string bad) { return bad.Substring(0, bad.Length - 4) + "тся"; }
        private static string Hyphen(string bad) { return bad.Replace(' ', '-'); }
        private static Regex Word(string words) { return new Regex(@"(?<![\p{L}'])(?:" + words + @")(?![\p{L}'])", RegexOptions.Compiled); }

        private static Rule Add(string language, string wrong, string right, string unless = null) { return Add(language, wrong, delegate { return right; }, unless); }

        private static Rule Add(string language, string wrong, Func<string, string> fix, string unless = null)
        {
            Rule rule = new Rule();
            rule.Language = language;
            rule.Wrong = new Regex(@"(?<![\p{L}\d'-])(?:" + wrong + ")$", RegexOptions.Compiled);
            rule.Fix = fix;
            if (unless != null) rule.Unless = Word(unless);
            Rules.Add(rule);
            return rule;
        }

        /// <param name="line">The text before the caret, up to the space after the last word or one letter further.</param>
        /// <param name="exists">Whether a word is known in a language; always false for languages that are off.</param>
        /// <returns>Null when there is nothing to fix.</returns>
        internal static Mark Advise(string line, Func<string, string, bool> exists)
        {
            System.Text.RegularExpressions.Match end = Ending.Match(line);
            if (!end.Success) return null;
            string text = end.Groups[1].Value, trailing = end.Groups[2].Value;
            // Only the sentence, or the part of it after a comma, says something about the word.
            int from = text.LastIndexOfAny(".!?\u2026,;:()\"\u00AB\u00BB\u201C\u201D".ToCharArray()) + 1;
            while (from < text.Length && text[from] == ' ') from++;
            string part = text.Substring(from), lower = part.Replace('\u2019', '\'').ToLowerInvariant();
            foreach (Rule rule in Rules)
            {
                System.Text.RegularExpressions.Match match = rule.Wrong.Match(lower);
                if (!match.Success || !exists("a", rule.Language) && !exists("я", rule.Language)) continue;
                if (rule.Unless != null && rule.Unless.IsMatch(lower.Substring(0, match.Index))) continue;
                if (rule.KnownNext && !exists(lower.Substring(lower.LastIndexOf(' ') + 1), rule.Language)) continue;
                Group bad = match.Groups["bad"];
                string fresh = rule.Fix(bad.Value);
                if (rule.MustExist && !exists(fresh, rule.Language)) continue;
                string typed = part.Substring(bad.Index, bad.Length), rest = part.Substring(bad.Index + bad.Length);
                if (fresh == bad.Value || (typed == "A" && bad.Index > 0)) continue; // A single capital is a name: "from A into B".
                Mark mark = new Mark();
                mark.Key = typed + rest;
                mark.Shown = Cased(typed, fresh) + rest;
                mark.Old = mark.Key + trailing;
                mark.Fresh = mark.Shown + trailing;
                return mark;
            }
            return null;
        }

        private static string Cased(string typed, string fresh)
        {
            if (typed.Length > 1 && typed == typed.ToUpperInvariant()) return fresh.ToUpperInvariant();
            return Char.IsUpper(typed[0]) ? Char.ToUpperInvariant(fresh[0]) + fresh.Substring(1) : fresh;
        }
    }
}

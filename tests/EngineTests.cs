using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Text;
namespace Endless { static class EngineTests {
    static int failures;
    static void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("FAIL " + what); } }
    static bool Has(Advice a, string w) { return a.Words.Contains(w); }
    static string Show(Advice a) { return (a.Misspelled ? "bad" : "ok") + (a.Certain ? "! " : " ") + String.Join(", ", a.Words.ToArray()); }
    static int Main(string[] args) {
        Console.OutputEncoding = Encoding.UTF8;
        Stopwatch clock = Stopwatch.StartNew();
        PersonalWords own = new PersonalWords(null);
        Engine e = new Engine(args[0], own);
        Console.WriteLine("loaded in " + clock.ElapsedMilliseconds + " ms: " + e.Describe());
        int top1 = 0, top3 = 0, total = 0, certain = 0, wrong = 0; double worst = 0, sum = 0;
        e.Advise("warmup", true, "en"); e.Advise("wrmupp", true, "en");
        foreach (string line in File.ReadAllLines(args[1])) {
            if (line.Length == 0 || line[0] == '#') continue;
            int s = line.IndexOf(' '); string typed = line.Substring(0, s), meant = line.Substring(s + 1);
            if (typed == meant) { Check(!e.Advise(typed, true, "en").Misspelled, typed + " is fine"); continue; }
            clock.Restart(); Advice a = e.Advise(typed, true, "en"); double ms = clock.Elapsed.TotalMilliseconds; worst = Math.Max(worst, ms); sum += ms;
            total++; if (a.Words.Count > 0 && a.Words[0] == meant) top1++; if (Has(a, meant)) top3++;
            if (a.Certain) { certain++; if (a.Words[0] != meant) { wrong++; Console.WriteLine("  WRONG-CERTAIN " + typed + " -> " + a.Words[0]); } }
            if (a.Words.Count == 0 || a.Words[0] != meant) Console.WriteLine("  " + typed + " (" + meant + "): " + Show(a));
        }
        Console.WriteLine("typos " + total + ": first " + top1 + ", in three " + top3 + "; certain " + certain + ", of those wrong " + wrong + "; avg ms " + (sum / total).ToString("0.0") + " worst " + worst.ToString("0.0"));
        Check(top1 >= total * 0.88, "first suggestion right at least 88%"); Check(top3 >= total * 0.95, "one of three right at least 95%"); Check(wrong == 0, "never certain and wrong");
        foreach (string w in "shoul definat beaut tomor recei Hel wri progr understa dont HEL dis suggesti becau th".Split(' ')) { clock.Restart(); Advice a = e.Advise(w, false, "en"); Console.WriteLine("  " + w + "... " + Show(a) + "  " + clock.Elapsed.TotalMilliseconds.ToString("0.0") + "ms"); }
        Check(e.Advise("shoul", false, "en").Words[0] == "should", "completes should");
        Check(Has(e.Advise("definat", false, "en"), "definitely"), "completes a misspelled beginning");
        Check(Has(e.Advise("Hel", false, "en"), "Help"), "keeps capital"); Check(Has(e.Advise("HEL", false, "en"), "HELP"), "keeps all caps");
        foreach (string w in "the from house works its were gonna lol I'm can't Discord writer's".Split(' ')) Check(!e.Advise(w, true, "en").Misspelled, w + " accepted");
        Check(e.Advise("somthing", true, "en").Misspelled, "learned typo is still a typo");
        Check(Has(e.Advise("BECUSE", true, "en"), "BECAUSE"), "typo in capitals"); Check(!e.Advise("NASA", true, "en").Misspelled && !e.Advise("LONDON", true, "en").Misspelled, "capitals accepted");
        Check(!e.Advise("Zxqwv", true, "en").Certain, "gibberish is never certain");
        Check(e.Advise("Zorblax", true, "en").Misspelled, "unknown name flagged first"); own.Add("Zorblax");
        Check(!e.Advise("Zorblax", true, "en").Misspelled, "added word accepted"); Check(Has(e.Advise("Zorb", false, "en"), "Zorblax"), "added word completes");
        foreach (string p in "превет:привет:ru сдесь:здесь:ru малоко:молоко:ru харашо:хорошо:ru пожалуста:пожалуйста:ru превіт:привіт:uk".Split(' ')) { string[] q = p.Split(':'); Advice a = e.Advise(q[0], true, q[2]); Console.WriteLine("  " + q[0] + ": " + Show(a)); Check(Has(a, q[1]), p); }
        foreach (string p in "приве:привет:ru спаси:спасибо:ru пожал:пожалуйста:ru сего:сегодня:ru здрав:здравствуйте:ru дяк:дякую:uk сього:сьогодні:uk будь:будьте:uk".Split(' ')) { string[] q = p.Split(':'); Advice a = e.Advise(q[0], false, q[2]); Console.WriteLine("  " + q[0] + "... " + Show(a)); Check(Has(a, q[1]), p); }
        foreach (string w in "и я что ещё еще всё сделаю нормально".Split(' ')) Check(!e.Advise(w, true, "ru").Misspelled, w + " accepted");
        foreach (string w in "і я що ще зробимо сьогодні п'ять".Split(' ')) Check(!e.Advise(w, true, "uk").Misspelled, w + " accepted");
        Check(!e.Advise("привет", true, "ru").Misspelled, "ru ok"); Check(!e.Advise("дякую", true, "uk").Misspelled, "uk ok");
        Check(e.Advise("ы", false, "ru").Words.Count == 0 && e.Advise("", false, "en").Words.Count == 0 && e.Advise("日本", true, "ja").Words.Count == 0, "nothing to say");
        // Every known typo is fixed at once, and what it becomes is no mistake itself.
        foreach (string code in new[] { "ru", "uk" }) { var seen = new HashSet<string>(); foreach (string line in File.ReadAllLines(Path.Combine(args[0], code + ".fix.txt"))) { if (line[0] == '#') continue; int s = line.IndexOf(' '); string typed = line.Substring(0, s), meant = line.Substring(s + 1); Advice v = e.Advise(typed, true, code);
            Check(v.Certain && v.Words[0] == meant, code + " list: " + typed + " should be " + meant + ", got " + Show(v)); Check(seen.Add(typed) && meant == meant.Trim() && PersonalWords.IsWord(typed), code + " list: line for " + typed); if (PersonalWords.IsWord(meant)) Check(!e.Advise(meant, true, code).Misspelled, code + " list: " + meant + " accepted"); } }
        Check(e.Advise("Незнаю", true, "ru").Words[0] == "Не знаю", "list keeps the capital"); foreach (string w in "память мясо пять девять".Split(' ')) Check(!e.Advise(w, true, "ru").Misspelled, w + " is fine in Russian");
        // The same where Windows has no Ukrainian spell checker.
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic; Engine bare = new Engine(args[0], new PersonalWords(null)); object uk = ((System.Collections.IDictionary)typeof(Engine).GetField("languages", Hidden).GetValue(bare))["uk"]; uk.GetType().GetField("Speller", Hidden).SetValue(uk, null);
        foreach (string line in File.ReadAllLines(Path.Combine(args[0], "uk.fix.txt"))) { string meant = line.Substring(line.IndexOf(' ') + 1), typed = line.Substring(0, line.IndexOf(' ')); if (line[0] == '#') continue; Advice v = bare.Advise(typed, true, "uk"); Check(v.Certain && v.Words[0] == meant, "no spell checker: " + typed + ", got " + Show(v)); if (PersonalWords.IsWord(meant)) Check(!bare.Advise(meant, true, "uk").Misspelled, "no spell checker: " + meant + " accepted"); }
        // Ukrainian words with an apostrophe are in the word list, so they complete and are fixed in every form, with and without a spell checker.
        foreach (Engine u in new[] { e, bare }) { string who = u == e ? "" : "no spell checker: ";
            foreach (string w in "п'ять здоров'я м'ясо сім'я сім'ю комп'ютер пам'ятаю обов'язково зв'язок любов'ю об'єкт в'язниця п’ять здоровʼя".Split(' ')) Check(!u.Advise(w, true, "uk").Misspelled, who + w + " accepted");
            foreach (string p in "пам:пам'ятаєш обовя:обов'язково здоровя:здоров'я компют:комп'ютер Памят:Пам'ятаєш".Split(' ')) { string[] q = p.Split(':'); Advice v = u.Advise(q[0], false, "uk"); Check(Has(v, q[1]), who + "completes " + p + ", got " + Show(v)); }
            foreach (string p in "памятаєте:пам'ятаєте запамятаю:запам'ятаю зобовязаний:зобов'язаний Пяний:П'яний слов'ян:".Split(' ')) { string[] q = p.Split(':'); Advice v = u.Advise(q[0], true, "uk"); Check(q[1] == "" ? !v.Misspelled : v.Certain && v.Apostrophe && v.Words[0] == q[1], who + "apostrophe " + p + ", got " + Show(v)); }
            Check(!u.Advise("память", true, "ru").Misspelled && !u.Advise("агенство", true, "uk").Apostrophe && !u.Advise("dont", true, "en").Apostrophe, who + "only missing Ukrainian apostrophes"); Advice brief = u.Advise("бюсь", true, "uk"); Check(!brief.Certain && Has(brief, "б'юсь"), who + "a short word is only suggested, got " + Show(brief)); }
        foreach (string w in "ять яті ясо зв".Split(' ')) Check(!e.Exists(w, "uk"), "half a word is no word: " + w);
        // Applied without asking only when it is clear. The second word is what was meant, with two mistakes in it.
        foreach (string p in new[] { "becuse:because:en", "teh:the:en", "recieve:receive:en", "tommorow:tomorrow:en", "alot:a lot:en", "afyer:after:en", "coutnry:country:en", "famliy:family:en" }) { string[] q = p.Split(':'); Advice v = e.Advise(q[0], true, q[2]); Check(v.Certain && v.Words[0] == q[1], "clear: " + p + ", got " + Show(v)); }
        foreach (string p in "outdelves:ourselves:en reblic:republic:en taition:tradition:en sjold:should:en prending:pretending:en decarsed:deceased:en померд:посеред:uk вчіру:вечірку:uk".Split(' ')) { string[] q = p.Split(':'); Advice v = e.Advise(q[0], true, q[2]); Check(!v.Certain, "unclear: " + p + ", got " + Show(v)); }
        // How far ahead the first word has to be. Checked without words, because the spell checker of every Windows suggests others: it says "trough" for "tjrow", whose lead is 2.31, or "throw".
        Func<string, float, double> lead = (choice, cost) => (double)typeof(Engine).GetMethod("LeadNeeded", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, new object[] { "throw", choice, cost });
        Check(lead("throw", 0.75f) < 2.31 && lead("trough", 0.75f) > 2.31 && lead("trough", 0.75f) < 3.2, "a usual slip needs a larger lead when the spell checker says something else");
        Check(lead("throw", 0.9f) == 3.2 && Double.IsInfinity(lead("trough", 0.9f)) && Double.IsInfinity(lead(null, 0.75f)), "other mistakes need the spell checker to agree");
        Advice alone = bare.Advise("вибачье", true, "uk"); Check(alone.Words[0] == "вибачте" && !alone.Certain, "no spell checker, so only suggested, got " + Show(alone));
        // A word brought back after a fix is still offered one, but not changed without asking, also after a restart.
        string keptFile = Path.Combine(Path.GetTempPath(), "endless-write-kept"); Directory.CreateDirectory(keptFile); File.Delete(Path.Combine(keptFile, "my-kept.txt")); PersonalWords keeper = new PersonalWords(Path.Combine(keptFile, "my-words.txt")); keeper.Kept.Add("Recieve"); keeper.Kept.Add("think that");
        keeper = new PersonalWords(Path.Combine(keptFile, "my-words.txt")); Engine ke = new Engine(args[0], keeper); Advice ka = ke.Advise("recieve", true, "en"); Check(!ka.Certain && ka.Misspelled && ka.Words[0] == "receive", "kept: " + Show(ka)); Check(ke.Advise("teh", true, "en").Certain, "others are still fixed"); Check(keeper.Kept.All().Count == 1, "only single words are kept");
        for (int i = 0; i < 3; i++) keeper.Typos.Learn("recieve", "receive", true); Check(!ke.Advise("recieve", true, "en").Certain, "kept wins over learned"); string again = ""; keeper.Kept.Removed += delegate(string w) { again = w; }; keeper.Kept.Remove("recieve"); Check(ke.Advise("recieve", true, "en").Certain && again == "recieve" && new PersonalWords(Path.Combine(keptFile, "my-words.txt")).Kept.All().Count == 0, "and fixed again"); Directory.Delete(keptFile, true);
        // An unknown word is left alone once it was typed three times. Obvious mistakes, the user's own typos and what the lists know better are not.
        PersonalWords often = new PersonalWords(null); Engine oe = new Engine(args[0], often); Action<string, string, int> type3 = (text, code, times) => { for (int i = 0; i < times; i++) oe.CountUnknown(text, 0, code); }; Func<string, string, bool> bad = (w, code) => oe.Advise(w, true, code).Misspelled;
        Check(bad("Zorblax", "en"), "unknown at first"); type3("ask Zorblax, please", "en", 2); Check(bad("Zorblax", "en"), "twice is not enough"); type3("ask zorblax", "en", 1); Check(!bad("Zorblax", "en") && !bad("zorblax", "en") && oe.Advise("Zorblax", true, "en").Words.Count == 0 && oe.Judge("zorblax", "en") == 1, "left alone after three times"); Check(bad("Zorblaxq", "en") && !often.Contains("Zorblax"), "only that word, and it is not added");
        type3("becuse teh recieve", "en", 5); foreach (string w in "becuse teh recieve".Split(' ')) Check(oe.Advise(w, true, "en").Certain, w + " is still fixed"); often.Kept.Add("recieve"); type3("recieve", "en", 3); Check(!bad("recieve", "en"), "brought back after a fix, and then typed three times"); often.Kept.Add("alot"); type3("alot", "en", 5); Check(bad("alot", "en"), "a typo from the list is still offered its fix");
        often.Typos.Learn("wqrld", "world", true); type3("wqrld", "en", 5); Check(bad("wqrld", "en"), "the user's own typo is not counted"); often.Typos.Learn("zorblax", "relax", true); Check(oe.Advise("zorblax", true, "en").Words[0] == "relax", "corrected later: a typo after all");
        oe.CountUnknown("Qwixly Qwixly Qwixly", 14, "en"); Check(bad("Qwixly", "en"), "only the new part is counted"); type3("привет Жмыхобрек", "ru", 3); Check(!bad("Жмыхобрек", "ru"), "Russian"); type3("памятаю", "uk", 5); Check(oe.Advise("памятаю", true, "uk").Apostrophe, "missing apostrophes are still put in");
        // The user's own typos
        LearnedTypos t = own.Typos; Func<string, bool, string> first = (w, end) => { Advice v = e.Advise(w, end, "en"); return (v.Words.Count > 0 ? v.Words[0] : "-") + (v.Certain ? "!" : "") + (v.Words.Count > 3 || v.Words.Count != v.Originals.Count ? " BAD LIST" : ""); };
        string before = first("wrld", true); Check(before.StartsWith("world"), "wrld gives world, got " + before); t.Learn("wrld", "wild", true); Check(first("wrld", true) == "wild", "a chosen word comes first, unsure: " + first("wrld", true)); Check(first("Wrld", true) == "Wild" && first("wrld", false) == "wild", "also in capitals and before the space");
        t.Learn("wrld", "wild", true); t.Learn("Wrld", "wild", true); Check(first("wrld", true) == "wild!", "sure after three times"); Check(first("wrld", false) == "wild", "never sure before the space"); t.Learn("wrld", "world", true); Check(first("wrld", true) == "wild", "unsure again once it meant something else");
        t.Learn("wrld", "world", true); t.Learn("wrld", "world", true); Check(first("wrld", true).StartsWith("world"), "of equals the latest"); Check(t.Forget("wrld") != null && t.Forget("wrld") == null && first("wrld", true) == before, "forgotten");
        t.Learn("shoul", "should", false); t.Learn("hl", "help", false); t.Learn("the", "the", true); t.Learn("a b", "ab", true); Check(t.All().Count == 0, "completions are no typos"); t.Learn("definat", "definitely", false); Check(first("definat", false) == "definitely", "a misspelled beginning is learned");
        t.Learn("Zorblqx", "Zorblax", true); Check(e.Advise("zorblqx", true, "en").Misspelled, "learned typo is a mistake"); own.Add("Zorblqx"); Check(t.Find("zorblqx") == null && !e.Advise("Zorblqx", true, "en").Misspelled, "an added word is no typo"); t.Learn("house", "horse", true); Check(!e.Advise("house", true, "en").Misspelled, "real words stay fine"); t.Learn("нра", "нравится", true); Check(e.Advise("нра", true, "ru").Words[0] == "нравится", "ru");
        string file = Path.GetTempFileName(); LearnedTypos saved = new LearnedTypos(file); saved.Learn("alot", "a lot", true); saved.Learn("becuse", "because", true); saved.Learn("becuse", "became", true); saved = new LearnedTypos(file); Check(saved.Find("alot").Meant == "a lot" && saved.Find("becuse").Meant == "became" && saved.Find("becuse").Rival == 1 && saved.All().Count == 2, "saved and read back"); File.Delete(file);
        Console.WriteLine(failures == 0 ? "PASS" : failures + " FAILED"); return failures;
    } } }

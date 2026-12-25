// Which words follow each other: counting them, ranking with them, and guessing the next word. Uses a few made-up sentences.
using System; using System.Collections.Generic; using System.IO; using System.Text;
namespace Endless { static class PairsTests {
    static int failures;
    static void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("FAIL " + what); } }
    static void Before(string text, string want) { string got = Pairs.Previous(text); if (got != want) { failures++; Console.WriteLine("FAIL before '" + text + "' is '" + (got ?? "null") + "'"); } }
    static int Main(string[] a) {
        Console.OutputEncoding = Encoding.UTF8;
        Before("", ""); Before("see ", "see"); Before("Hi. See ", "See"); Before("Hi. ", ""); Before("really? ", ""); Before("well, ", null); Before("room 5 ", null); Before("well-", null); Before("well-known ", null); Before("(see ", "see"); Before("I don't ", "don't"); Before("пока. Я ", "Я"); Before("foo.bar ", null);
        string folder = Path.Combine(Path.GetTempPath(), "endless-write-pairs"); if (Directory.Exists(folder)) Directory.Delete(folder, true); Directory.CreateDirectory(folder);
        try {
            Packs packs = new Packs(folder, a[0]); PersonalWords own = new PersonalWords(null); Engine plain = new Engine(a[0], own, packs);
            var texts = new Dictionary<string, string> { { "en", "- See you tomorrow.|I'm from London.|He filled out the form.|a cup of tea, please|Fuck you.|Fuck you." }, { "ru", "Я тебя люблю.|Как дела?|Ты как, нормально?" }, { "uk", "Я тебе кохаю.|Як справи?" } };
            foreach (var t in texts) { var lines = new List<string>(); foreach (string l in t.Value.Split('|')) for (int i = 0; i < 5; i++) lines.Add(l); int at = 0; Pairs.Build(() => at < lines.Count ? lines[at++] : null, new Vocabulary(Path.Combine(a[0], t.Key + ".txt")), packs.PairsOf(t.Key)); }
            Pairs en = new Pairs(packs.PairsOf("en")); Func<string, string> follow = w => { var f = en.After(w); return f == null ? "null" : String.Join(" ", f.ConvertAll(p => p.Key + ":" + p.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)).ToArray()); };
            Check(follow("see") == "you:1" && follow("From") == "London:1" && follow("tea") == "null", "counted: " + follow("see") + ", " + follow("from") + ", " + follow("tea")); Check(follow("").Contains("I'm:"), "sentence starts: " + follow(""));
            Engine e = new Engine(a[0], own, packs); Func<Engine, string, bool, string, string, string> top = (x, w, end, l, before) => { Advice v = x.Advise(w, end, l, before); return v.Words.Count > 0 ? v.Words[0] : "-"; };
            foreach (string t in "tom:you:en:tomorrow лю:тебя:ru:люблю ко:тебе:uk:кохаю".Split(' ')) { string[] p = t.Split(':'); Check(top(e, p[0], false, p[2], p[1]) == p[3], t + " gave " + top(e, p[0], false, p[2], p[1])); }
            Check(top(plain, "tom", false, "en", "you") == top(plain, "tom", false, "en", null), "nothing changes without pairs"); Check(top(e, "frm", true, "en", "the") == "form" && top(e, "frm", true, "en", "I'm") == "from", "the word before decides: " + top(e, "frm", true, "en", "the") + ", " + top(e, "frm", true, "en", "I'm"));
            Check(!e.Advise("from", true, "en", "the").Misspelled, "a real word stays fine");
            Func<string, string, string> next = (w, l) => String.Join(",", e.Next(w, l).ToArray()); Check(next("See", "en") == "you" && next("from", "ru") == "London" && next("тебя", "ru") == "люблю" && next("як", "uk") == "справи", "next words: " + next("See", "en") + " " + next("from", "ru") + " " + next("тебя", "ru") + " " + next("як", "uk")); Check(next("tea", "en") == "" && next("", "en") == "" && plain.Next("see", "en").Count == 0, "no guess");
            packs.RemovePairs("en"); Check(!packs.HasPairs("en") && packs.HasPairs("ru"), "removed");
            // A server that does not say how long the file is: only the beginning is read
            using (var server = new System.Net.HttpListener()) { server.Prefixes.Add("http://127.0.0.1:18475/"); server.Start(); string usual = Packs.Subtitles; Packs.Subtitles = "http://127.0.0.1:18475/{0}/{1}"; long sent = 0; byte[] noise = new byte[1 << 20]; new Random(1).NextBytes(noise); for (int i = 0; i < noise.Length; i++) noise[i] = (byte)(i % 80 == 79 ? 10 : 'a' + noise[i] % 26);
                var serve = new System.Threading.Thread(() => { try { var c = server.GetContext(); c.Response.SendChunked = true; using (var zip = new System.IO.Compression.GZipStream(c.Response.OutputStream, System.IO.Compression.CompressionLevel.NoCompression)) for (int i = 0; i < 60; i++) { zip.Write(noise, 0, noise.Length); sent += noise.Length; } } catch (Exception) { } }) { IsBackground = true }; serve.Start();
                File.WriteAllText(Path.Combine(folder, "ca.txt"), "casa 100\ngat 50\n"); try { packs.DownloadPairs(Packs.Find("ca"), p => { }, () => false); Check(false, "too little text"); } catch (InvalidDataException x) { Check(x.Message.Contains("too little"), x.Message); } serve.Join(5000); Packs.Subtitles = usual; Check(sent > 10000000 && sent < 40000000, "stopped after the beginning: " + sent); }
        } finally { Directory.Delete(folder, true); }
        Console.WriteLine(failures == 0 ? "PASS pairs" : failures + " FAILED"); return failures;
    } } }

// Makes data/en.txt from the raw frequency list: drops misspellings (the raw list comes from film
// subtitles and is full of them), restores capitals ("london" -> "London") and adds contractions.
using System; using System.Collections.Generic; using System.IO; using System.Text; using System.Text.RegularExpressions;
namespace Endless { static class BuildVocabulary {
    // Russian and Ukrainian: keep what the spell checker accepts, and scale counts to match the English list.
    static int Cyrillic(string source, string target, string tag) {
        Speller speller = Speller.Create(tag); var output = new List<string>(); double scale = 0; int dropped = 0;
        var order = new List<string>(); var counts = new Dictionary<string, double>();
        foreach (string line in File.ReadLines(source)) {
            string[] p = line.Split(' '); if (p.Length != 2) continue;
            string w = p[0].Replace('\u2019', '\''); double f = double.Parse(p[1]); if (scale == 0) scale = 2e7 / f;
            if (!Regex.IsMatch(w, @"^[\u0400-\u04FF]+('[\u0400-\u04FF]+)?$")) { dropped++; continue; }
            if (w.Length == 1 && (tag == "ru-RU" ? "\u0430\u0432\u0438\u043a\u043e\u0441\u0443\u044f" : "\u0430\u0432\u0437\u0439\u043e\u0443\u044f\u0454\u0456\u0457").IndexOf(w[0]) < 0) { dropped++; continue; }
            if (!speller.IsCorrect(w)) { string title = Char.ToUpper(w[0]) + w.Substring(1); if (!speller.IsCorrect(title)) { dropped++; continue; } w = title; }
            if (speller.OnlyLearned(w)) { dropped++; Console.WriteLine("skipped a word Windows learned"); continue; }
            order.Add(w); counts[w] = f;
        }
        if (tag == "uk-UA") Join(source, order, counts);
        foreach (string w in order) output.Add(w + " " + Math.Max(1, counts[w] * scale).ToString("0"));
        File.WriteAllLines(target, output.ToArray(), new UTF8Encoding(false)); Console.WriteLine(tag + ": kept " + output.Count + ", dropped " + dropped); return 0;
    }
    // The raw Ukrainian list was cut at every apostrophe: "\u043f'\u044f\u0442\u044c" was counted as "\u043f" and "\u044f\u0442\u044c". This puts the halves together again
    // where the spell checker knows the whole word, and shares their counts out between the words they can be part of.
    // The checker accepts these second halves, but nobody writes them as words. Spelled out: "yat", "yati", "yaso", "yu", "yi", and the first half "zv".
    static readonly HashSet<string> Halves = new HashSet<string>("\u044f\u0442\u044c \u044f\u0442\u0456 \u044f\u0441\u043e \u044e \u0457 \u0437\u0432".Split(' '));
    // Before a dental the apostrophe only comes after a prefix.
    static readonly HashSet<string> Prefixes = new HashSet<string>("\u0437 \u0456\u0437 \u0431\u0435\u0437 \u0440\u043e\u0437 \u0432\u0456\u0434 \u043f\u0456\u0434 \u043d\u0430\u0434 \u043f\u0435\u0440\u0435\u0434 \u0456\u043d \u043a\u043e\u043d \u0430\u0434 \u0442\u0440\u0430\u043d\u0441 \u043f\u0430\u043d \u043f\u043e\u0441\u0442".Split(' '));
    // How much of the count of a half that is also a word by itself may come from cut words. Guesses, checked by reading the result.
    static double Cut(string half, double count) {
        if (half == "\u0432" || half.StartsWith("\u044f\u043a")) return 0.002;  // "v", and "yak" with its forms: hardly ever cut.
        return "\u044f\u044e\u0454\u0457".IndexOf(half[0]) >= 0 && count < 1000 ? 0.3 : 0.02;
    }
    // Real words, but far rarer than their halves make them look.
    static readonly Regex Rare = new Regex("^(?:\u0432'\u044f\u0437(?!\u043d|\u0435\u043d\u044c).*|\u0432'\u044e.*|\u0432'\u0454\u043c?.*|\u043f\u043e\u0432\u0456\u0440'.*|\u043a\u043e\u043f'\u044f\u043a.*|\u043a\u043e\u0440\u043e\u0432'\u044f\u043a.*|\u043d\u0430\u043c'\u044f.*|\u0434\u043e\u0432'\u044f\u0437.*|\u043f\u0430\u043f'\u0454|(?:\u0432\u0456\u0440|\u0442\u0456\u043c|\u0437\u0443\u0431|\u0433\u043e\u043b\u0443\u0431|\u0445\u043b\u043e\u043f|\u0437\u0432\u0456\u0440|\u043e\u0441\u0442\u0440\u043e\u0432|\u043e\u0441\u0442\u0440\u0456\u0432|\u0440\u0438\u0431)'.*|\u043c'\u044f\u0442\u044c|[\u043a\u043f]\u0456\u0432'\u044f.*)$");
    const double RareCount = 2, CommonCount = 40;
    static void Join(string source, List<string> order, Dictionary<string, double> counts) {
        var heads = new List<string>(); var tails = new List<string>(); var raw = new Dictionary<string, double>(); var most = new Dictionary<string, double>(); Speller speller = Speller.Create("uk-UA");
        foreach (string line in File.ReadLines(source)) {
            string[] p = line.Split(' '); if (p.Length != 2 || !Regex.IsMatch(p[0], "^[\u0430-\u0449\u044c\u044e\u044f\u0454\u0456\u0457\u0491]+$")) continue;
            string w = p[0]; bool own = counts.ContainsKey(w) && !Halves.Contains(w); double count = double.Parse(p[1]); raw[w] = count * (own ? Cut(w, count) : 1); if (own) most[w] = count / 2;
            if (w == "\u043a") continue; // The Russian "k".
            if ("\u044f\u044e\u0454\u0457".IndexOf(w[0]) >= 0) tails.Add(w);
            if (Prefixes.Contains(w) || (w.Length <= 8 && "\u0431\u043f\u0432\u043c\u0444\u0440\u043a".IndexOf(w[w.Length - 1]) >= 0)) heads.Add(w);
        }
        var pairs = new List<string[]>(); object gate = new object();
        System.Threading.Tasks.Parallel.ForEach(tails, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, () => Speller.Create("uk-UA"), (tail, state, mine) => {
            foreach (string head in heads) {
                string word = head + "'" + tail;
                if (word.Length > 16) continue;
                if (mine.IsCorrect(word) && !mine.OnlyLearned(word)) lock (gate) pairs.Add(new string[] { head, tail, word });
            }
            return mine;
        }, mine => { });
        pairs.Sort((a, b) => string.CompareOrdinal(a[2], b[2]));
        // Scale the guesses until the shares of each second half add up to its count, and those of each first half to no more than its own.
        var shares = new double[pairs.Count]; for (int i = 0; i < shares.Length; i++) shares[i] = raw[pairs[i][0]] * raw[pairs[i][1]] * (Rare.IsMatch(pairs[i][2]) ? 0.01 : 1);
        for (int round = 0; round < 60; round++) for (int half = 1; half >= 0; half--) {
            var sums = new Dictionary<string, double>();
            for (int i = 0; i < shares.Length; i++) { double sum; sums.TryGetValue(pairs[i][half], out sum); sums[pairs[i][half]] = sum + shares[i]; }
            for (int i = 0; i < shares.Length; i++) {
                string name = pairs[i][half]; double limit;
                if (half == 1 || !most.TryGetValue(name, out limit)) limit = raw[name];
                double factor = limit / sums[name]; if (factor < 1 || half == 1) shares[i] *= factor;
            }
        }
        int joined = 0;
        for (int i = 0; i < shares.Length; i++) {
            if (Rare.IsMatch(pairs[i][2])) shares[i] = Math.Min(shares[i], RareCount);
            if (shares[i] < 1) continue;
            order.Add(pairs[i][2]); counts[pairs[i][2]] = shares[i]; joined++;
            foreach (string half in new string[] { pairs[i][0], pairs[i][1] }) if (counts.ContainsKey(half)) counts[half] = Math.Max(0.05, counts[half] - shares[i]);
        }
        order.RemoveAll(w => Halves.Contains(w));
        // Some people leave the apostrophe out, and those words were not cut.
        foreach (string w in new List<string>(raw.Keys)) {
            if (counts.ContainsKey(w)) continue;
            for (int i = 1; i < w.Length; i++) {
                if ("\u044f\u044e\u0454\u0457".IndexOf(w[i]) < 0) continue;
                string word = w.Substring(0, i) + "'" + w.Substring(i);
                if (counts.ContainsKey(word) || !speller.IsCorrect(word) || speller.OnlyLearned(word)) continue;
                order.Add(word); counts[word] = raw[w]; joined++;
            }
        }
        // What people often write without an apostrophe is common, whatever the shares say.
        foreach (string line in File.ReadLines(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source)), "uk.fix.txt"))) {
            string w = line.Substring(line.IndexOf(' ') + 1).Trim(); double count;
            if (line[0] == '#' || w.IndexOf('\'') < 0 || w.IndexOf(' ') >= 0) continue;
            if (!counts.TryGetValue(w, out count)) { order.Add(w); joined++; }
            counts[w] = Math.Max(count, CommonCount);
        }
        Console.WriteLine("put together " + joined + " words with an apostrophe");
    }
    static int Main(string[] args) {
        if (args.Length == 3) return Cyrillic(args[0], args[1], args[2]);
        // Checked against two dictionaries: words Windows learned from this user's typing are only in one of them.
        Speller us = Speller.Create("en-US"), gb = Speller.Create("en-GB");
        Func<string, bool> correct = x => us.IsCorrect(x) && (!us.OnlyLearned(x) || gb.IsCorrect(x));
        HashSet<string> chat = new HashSet<string>(("lol btw omg idk imo gonna wanna gotta kinda sorta dunno lemme gimme yeah yep nope nah hmm ok okay thx pls plz " +
            "app apps ai blog online email emails website login username discord youtube github google chat bot admin mod meme memes emoji server stream " +
            "streamer video videos smartphone offline screenshot download upload config backend frontend api gpu cpu ui dev devs repo wifi bluetooth").Split(' '));
        // The spell checker accepts anything in capitals, so these are listed by hand.
        HashSet<string> acronyms = new HashSet<string>("usa nasa fbi cia dna dvd nyc ufo html http https url usb pdf nato nypd lapd faq diy vip rpg fps npc".Split(' '));
        Dictionary<string, double> words = new Dictionary<string, double>();
        int kept = 0, dropped = 0;
        foreach (string line in File.ReadLines(args[0])) {
            string[] p = line.Split(' ');
            if (p.Length != 2 || !Regex.IsMatch(p[0], "^[a-z]+$")) continue;
            string w = p[0]; double f = double.Parse(p[1]);
            if (w.Length == 1 && w != "a" && w != "i") continue;
            if (!chat.Contains(w)) {
                string title = Char.ToUpper(w[0]) + w.Substring(1);
                if (correct(w) && w != "i") { }
                else if (correct(title)) w = title;
                else if (acronyms.Contains(w)) w = w.ToUpper();
                else { dropped++; continue; }
            } else { f = Math.Max(f, 60000); chat.Remove(w); }
            words[w] = f; kept++;
        }
        foreach (string w in chat) words[w] = 60000;
        foreach (string s in ("I'm:6e6 don't:4e6 it's:7e6 you're:3e6 that's:4e6 can't:1.8e6 I'll:2.5e6 he's:2e6 I've:1.5e6 didn't:1.4e6 we're:1.5e6 what's:1.4e6 there's:1.1e6 let's:1.1e6 " +
            "she's:1.1e6 doesn't:7e5 they're:8e5 won't:7e5 I'd:9e5 isn't:6e5 you've:6e5 you'll:7e5 we'll:7e5 we've:6e5 wouldn't:4.5e5 couldn't:3.5e5 wasn't:4.5e5 haven't:4e5 you'd:5e5 " +
            "aren't:3e5 who's:4e5 shouldn't:1.5e5 it'll:1.5e5 they've:2e5 they'll:2e5 he'll:2.5e5 she'll:1.2e5 he'd:2e5 she'd:1.2e5 we'd:1.5e5 they'd:1.2e5 weren't:1.5e5 hasn't:1.5e5 hadn't:1e5 " +
            "here's:4e5 where's:4e5 how's:2e5 that'll:9e4 y'all:6e4 o'clock:5e4 everyone's:3e4 everything's:4e4 something's:4e4 nobody's:2e4 someone's:3e4 mustn't:1e4 needn't:1e4 today's:4e4 who'd:2e4 who'll:2e4").Split(' ')) {
            string[] p = s.Split(':'); words[p[0]] = double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
        }
        List<string> output = new List<string>(); List<KeyValuePair<string, double>> all = new List<KeyValuePair<string, double>>(words);
        all.Sort(delegate(KeyValuePair<string, double> a, KeyValuePair<string, double> b) { int c = b.Value.CompareTo(a.Value); return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key); });
        foreach (var x in all) output.Add(x.Key + " " + x.Value.ToString("0"));
        File.WriteAllLines(args[1], output.ToArray(), new UTF8Encoding(false));
        Console.WriteLine("kept " + kept + ", dropped " + dropped + ", total " + all.Count);
        return 0;
    } } }

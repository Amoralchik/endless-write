// Makes data/en.txt from the raw frequency list: drops misspellings (the raw list comes from film
// subtitles and is full of them), restores capitals ("london" -> "London") and adds contractions.
using System; using System.Collections.Generic; using System.IO; using System.Text; using System.Text.RegularExpressions;
namespace Endless { static class BuildVocabulary {
    // Russian and Ukrainian: keep what the spell checker accepts, and scale counts to match the English list.
    static int Cyrillic(string source, string target, string tag) {
        Speller speller = Speller.Create(tag); var output = new List<string>(); double scale = 0; int dropped = 0;
        foreach (string line in File.ReadLines(source)) {
            string[] p = line.Split(' '); if (p.Length != 2) continue;
            string w = p[0].Replace('\u2019', '\''); double f = double.Parse(p[1]); if (scale == 0) scale = 2e7 / f;
            if (!Regex.IsMatch(w, @"^[\u0400-\u04FF]+('[\u0400-\u04FF]+)?$")) { dropped++; continue; }
            if (w.Length == 1 && (tag == "ru-RU" ? "\u0430\u0432\u0438\u043a\u043e\u0441\u0443\u044f" : "\u0430\u0432\u0437\u0439\u043e\u0443\u044f\u0454\u0456\u0457").IndexOf(w[0]) < 0) { dropped++; continue; }
            if (!speller.IsCorrect(w)) { string title = Char.ToUpper(w[0]) + w.Substring(1); if (!speller.IsCorrect(title)) { dropped++; continue; } w = title; }
            if (speller.OnlyLearned(w)) { dropped++; Console.WriteLine("skipped a word Windows learned"); continue; }
            output.Add(w + " " + (f * scale).ToString("0"));
        }
        File.WriteAllLines(target, output.ToArray(), new UTF8Encoding(false)); Console.WriteLine(tag + ": kept " + output.Count + ", dropped " + dropped); return 0;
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

// Short words that stand for a longer text: the file, the offer, and that the text stays as it was saved. Nothing is typed.
using System; using System.Collections.Generic; using System.IO; using System.Reflection; using System.Text;
namespace Endless { static class ShortcutsTests {
    static int failures; const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, Hidden).GetValue(o); }
    static void Set(object o, string f, object v) { o.GetType().GetField(f, Hidden).SetValue(o, v); }
    static void Is(string what, object got, object want) { if (!Equals(got, want)) { failures++; Console.WriteLine("FAIL " + what + ": '" + got + "' expected '" + want + "'"); } }
    static int Main(string[] a) {
        Console.OutputEncoding = Encoding.UTF8; string folder = Path.Combine(Path.GetTempPath(), "endless-write-shortcuts"); if (Directory.Exists(folder)) Directory.Delete(folder, true); Directory.CreateDirectory(folder); string file = Path.Combine(folder, "my-shortcuts.txt");
        const string Address = "221B Baker St., Flat 2, London NW1"; Shortcuts s = new Shortcuts(file); Is("nothing at first", s.Find("addr"), null);
        s.Save("Addr", Address); s.Save("eml", "me@example.com"); s.Save("omw", "on my way"); s.Save("адр", "вул. Хрещатик, 1"); s.Save("smile", "\U0001F600 hi"); s = new Shortcuts(file);
        Is("kept", s.All.Count, 5); Is("found", s.Find("addr"), Address); Is("capitals do not matter", s.Find("ADDR"), Address); Is("cyrillic", s.Find("адр"), "вул. Хрещатик, 1"); Is("only the whole word", s.Find("add"), null);
        Is("starts a sentence", s.Find("Omw"), "On my way"); Is("addresses keep their letters", s.Find("Eml"), "me@example.com");
        s.Save("mail", "me@example.org", "eml"); Is("renamed", new Shortcuts(file).Find("eml") + "|" + new Shortcuts(file).Find("mail"), "|me@example.org"); s.Remove("mail"); Is("removed", new Shortcuts(file).Find("mail"), null);
        Is("lines are joined", Shortcuts.OneLine(" 1 Main St\r\n\r\nKyiv,\n01001\tUkraine "), "1 Main St, Kyiv, 01001 Ukraine"); Is("emoji are not put in by themselves", Shortcuts.CanUndo("\U0001F600") + "" + Shortcuts.CanUndo("e\u0301") + Shortcuts.CanUndo(Address), "FalseFalseTrue");
        // A file that cannot be read right now must not be replaced by an empty one.
        string all = File.ReadAllText(file); using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) { Shortcuts blind = new Shortcuts(file); blind.LastError = null; blind.Save("new", "text"); Is("reports it", blind.LastError != null, true); Is("changes nothing", blind.All.Count, 0); } Is("file unharmed", File.ReadAllText(file), all);
        File.AppendAllText(file, "sig Best regards\r\n"); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5)); s.Reload(); Is("edited outside", s.Find("sig"), "Best regards");

        // What is offered, and what taking it does.
        PersonalWords personal = new PersonalWords(null); Settings settings = new Settings(Path.Combine(folder, "settings.txt")); Keyboard k = new Keyboard(settings); k.Inject = delegate { }; IntPtr window = new IntPtr(1); k.Focus = delegate { return window; }; Keyboard.Down = delegate { return false; }; k.KeyDown(0x7C, 0); Typing t = Get<Typing>(k, "typing");
        Advisor advisor = new Advisor(a[0], null, k, settings, personal, s, new Predictor(settings, folder)); Set(advisor, "engine", new Engine(a[0], personal)); MethodInfo make = typeof(Advisor).GetMethod("Make", Hidden, null, new[] { typeof(string), typeof(string), typeof(string), typeof(string) }, null), accept = typeof(Keyboard).GetMethod("Accept", Hidden);
        Func<string, string, Offer> offer = (word, end) => { t.Reset(true, false); foreach (char c in "to " + word + end) t.Type(c); Offer made = (Offer)make.Invoke(advisor, new object[] { word, end, "en", "to " + word + end }); if (made != null) made.Version = t.Version; return made; };
        string learned = ""; int published = 0; k.Picked += delegate(string w) { learned += w; }; k.Corrected += delegate(string typed, string meant, bool end) { learned += typed; }; k.Changed += delegate { published++; };
        Offer o = offer("addr", ""); Is("comes first", o.Words[0], Address); Is("words stay within reach", o.Words.Length > 1 && o.Words.Length == o.Meant.Length && o.Words.Length == o.Replacements.Length && o.Words.Length <= Engine.MaxWords, true); Is("not to be added", o.CanAdd, false);
        accept.Invoke(k, new object[] { o, 0, false }); Is("typed", t.Take().Line, "to " + Address + " "); Is("not a personal word or a typo", learned + published, "0");
        o = offer("addr", ""); accept.Invoke(k, new object[] { o, 1, false }); Is("another choice is an ordinary word", learned.Length > 0, true);
        o = offer("addr", " "); Is("sure after a space", o.Certain, true); accept.Invoke(k, new object[] { o, 0, true }); Is("applied", t.Take().Line, "to " + Address + " "); Is("backspace takes it back", k.KeyDown(8, 0) + t.Take().Line, "Trueto addr "); Is("and leaves it alone", Get<HashSet<string>>(k, "leaveAlone").Contains("addr"), true); Is("still offered", t.Take().Word, "addr");
        o = offer("addr", " "); accept.Invoke(k, new object[] { o, 0, true }); window = new IntPtr(2); Is("nothing is taken back in another window", k.KeyDown(8, 0) + "" + t.Take().Word, "False");
        Is("before a comma", offer("addr", ", ").Replacements[0], Address + ", "); Is("emoji only when asked", offer("smile", " ").Certain, false); Is("other words as before", offer("becuse", " ").Shortcut + offer("becuse", " ").Words[0], "Falsebecause"); Is("a good word stays quiet", offer("house", " "), null);
        s.Save("becuse", "because"); Is("no choice twice", Array.FindAll(offer("becuse", " ").Words, delegate(string w) { return w == "because"; }).Length, 1);
        s.Save("long", new string('x', 200)); o = offer("long", ""); Is("long text is cut on the strip only", o.Words[0].Length + " " + o.Replacements[0].Trim().Length, "44 200");

        // The saved text is not looked at for mistakes, and typing goes on as usual after it.
        s.Save("strt", "вул. Хрещчатик"); o = offer("strt", ""); accept.Invoke(k, new object[] { o, 0, false }); Is("not checked", t.Take().Word, null); t.Type('x'); Is("nor from the next word", t.Take().Word + t.Take().EarlierWord, "x"); t.Backspace(); Is("nor after going back", t.Take().Word, null); t.Backspace(); t.Backspace(); Is("nor inside it", t.Take().Word, null);
        t.Type(' '); foreach (char c in "becuse ") t.Type(c); Snapshot now = t.Take(); Is("the next word is", now.Word, "becuse"); Is("typed or not", now.Typed("becuse ") + "" + now.Typed("Хрещчати becuse "), "TrueFalse");
        foreach (char c in new string('a', 250) + " becuse ") t.Type(c); Is("long text later", t.Take().Word, "becuse"); t.Reset(true, false); foreach (char c in "becuse ") t.Type(c); Is("fresh start", t.Take().Word, "becuse");
        Directory.Delete(folder, true); Console.WriteLine(failures == 0 ? "PASS shortcuts" : failures + " FAILED"); return failures;
    } } }

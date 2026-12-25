// Reads the strip from another program, the way a screen reader does. Starts itself a second time to show the strip.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Runtime.InteropServices; using System.Threading; using System.Windows.Forms;
namespace Endless {
    // Public and not inside another class, or Windows may not call them.
    [ComVisible(true), Guid("146C3C17-F12E-4E22-8C27-F894B9B79C69"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IHandler { [PreserveSig] int Handle([MarshalAs(UnmanagedType.IUnknown)] object sender, int id); }
    [ComVisible(true)] public class Ear : IHandler { public int Handle(object sender, int id) { StripTests.Hear(sender); return 0; } }
  static class StripTests {
    static int failures; static readonly List<string> heard = new List<string>();
    static void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("FAIL " + what); } }
    // Only the parts of UI Automation used here. The gaps keep the order of the methods.
    [ComImport, Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E")] class Automation { }
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAutomation {
        void _VtblGap1_3(); IElement FromHandle(IntPtr window); void _VtblGap2_14(); [return: MarshalAs(UnmanagedType.IUnknown)] object AllConditions(); void _VtblGap3_10();
        void AddHandler(int id, IElement element, int scope, IntPtr cache, IHandler handler); }
    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IElement {
        void _VtblGap1_3(); IElements FindAll(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition); void _VtblGap2_3(); [return: MarshalAs(UnmanagedType.Struct)] object Property(int id); }
    [ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IElements { int Length(); IElement Get(int index); }
    internal static void Hear(object sender) { string name; try { name = (string)((IElement)sender).Property(30005); } catch (Exception e) { name = "error " + e.Message; } lock (heard) heard.Add(name); }
    static string Heard() { lock (heard) { string all = string.Join("|", heard.ToArray()); heard.Clear(); return all; } }

    static void Host() {
        var strip = new Popup(); bool speaks = true; strip.Speaks = () => speaks; IntPtr handle = strip.Handle; Console.WriteLine(handle.ToInt64()); strip.Clicked += (o, i) => Console.WriteLine("took " + i);
        Action<Offer, string> show = (o, hint) => { o.Caret = new System.Drawing.Rectangle(300, 300, 1, 20); strip.Present(o, hint, false); };
        new Thread(() => { string line; while ((line = Console.ReadLine()) != null) { string order = line; strip.Invoke((Action)delegate {
            if (order == "typo") show(new Offer { Word = "tommor", Words = new[] { "tomorrow", "Tommy" }, CanAdd = true, Misspelled = true }, "Tab");
            else if (order == "fast") foreach (string w in new[] { "to", "tom", "toma" }) show(new Offer { Word = w, Words = new[] { w + "x" } }, "\u2192");
            else if (order == "next") strip.Highlight(1); else if (order == "last") strip.Highlight(2); else if (order == "back") strip.Highlight(-1); else if (order == "hide") strip.Dismiss();
            else if (order == "mute") speaks = false; }); Console.WriteLine("done"); } Environment.Exit(0); }) { IsBackground = true }.Start();
        Application.Run(); }

    [MTAThread] static int Main(string[] a) {
        if (a.Length > 0) { var t = new Thread(Host); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); return 0; }
        // the words, without a window
        var offer = new Offer { Word = "teh", Words = new[] { "the", "tea" }, CanAdd = true };
        Check(Spoken.Describe(offer, 0, false, "Tab") == "the, Tab, 1 of 3" && Spoken.Describe(offer, 0, false, null) == "the, 1 of 3", "first word"); Check(Spoken.Describe(offer, 2, true, "Tab") == "Add \u201Cteh\u201D, 3 of 3", "adding a word");
        Check(Spoken.Describe(new Offer { Word = "ghbdtn", Words = new[] { "привет" }, Notice = "wrong layout" }, 0, false, "\u2192") == "привет, Right arrow, wrong layout", "notice and arrow");
        string file = Path.GetTempFileName(); var settings = new Settings(file); Check(settings.Announce, "on at first"); settings.Announce = false; settings.Save(); Check(!new Settings(file).Announce, "saved"); File.Delete(file);

        var info = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "host") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
        using (var host = Process.Start(info)) try {
            IntPtr window = new IntPtr(long.Parse(host.StandardOutput.ReadLine())); Func<string, string> tell = order => { host.StandardInput.WriteLine(order); return host.StandardOutput.ReadLine(); };
            var ui = (IAutomation)new Automation(); object any = ui.AllConditions(); var strip = ui.FromHandle(window); var ear = new Ear(); ui.AddHandler(20024, strip, 7, IntPtr.Zero, ear); Thread.Sleep(300);
            tell("typo"); Thread.Sleep(200); Check(Heard() == "", "waits for a pause"); Thread.Sleep(800); string said = Heard(); Check(said == "tomorrow, Tab, 1 of 3", "announced once: " + said);
            IElement list = ui.FromHandle(window); Check(Convert.ToInt32(list.Property(30003)) == 50008 && (string)list.Property(30005) == "Endless Write suggestions", "a list: " + list.Property(30003) + " " + list.Property(30005)); var items = list.FindAll(4, any); var names = new List<string>(); int chosen = -1; bool live = false;
            for (int i = 0; i < items.Length(); i++) { var e = items.Get(i); if (Convert.ToInt32(e.Property(30135)) == 1) live = true; if (Convert.ToInt32(e.Property(30003)) != 50007) continue; if ((bool)e.Property(30079)) chosen = names.Count; names.Add((string)e.Property(30005)); var r = (double[])e.Property(30001); Check(r[2] > 20 && r[3] > 20 && r[0] > 100, "place of a word: " + string.Join(" ", r)); }
            Check(string.Join("|", names.ToArray()) == "tomorrow|Tommy|Add \u201Ctommor\u201D" && chosen == 0, "words can be read: " + string.Join("|", names.ToArray()) + ", chosen " + chosen);
            Check(live, "the announcement is marked as live");
            tell("next"); Thread.Sleep(250); said = Heard(); Check(said == "Tommy, 2 of 3", "moving is announced at once: " + said); tell("last"); Thread.Sleep(250); said = Heard(); Check(said == "Add \u201Ctommor\u201D, 3 of 3", "last: " + said);
            tell("hide"); tell("fast"); Thread.Sleep(900); said = Heard(); Check(said == "tomax, Right arrow", "fast typing is announced once: " + said); tell("hide"); tell("typo"); tell("hide"); Thread.Sleep(800); said = Heard(); Check(said == "", "nothing after it is gone: " + said);
            tell("mute"); tell("typo"); tell("next"); Thread.Sleep(900); said = Heard(); Check(said == "", "silent when switched off: " + said);
        } finally { host.Kill(); }
        Console.WriteLine(failures == 0 ? "PASS strip" : failures + " FAILED"); return failures;
    } } }

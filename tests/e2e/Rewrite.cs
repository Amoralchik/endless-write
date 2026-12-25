// Rewrites text in real windows, with a pretend AI service. Takes over keyboard and clipboard for a few seconds; the clipboard is put back.
// EndlessWrite.exe may be running. Usage: Rewrite.exe editor.html
using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.IO; using System.Net; using System.Net.Sockets; using System.Runtime.InteropServices; using System.Text; using System.Threading; using System.Windows.Forms;
namespace Endless { static class RewriteDriver {
    delegate bool EnumProc(IntPtr h, IntPtr l); [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    // Windows only lets the program with the latest key press bring a window forward, so press one that does nothing.
    static void Front(IntPtr h) { var i = new Native.INPUT(); i.Type = 1; i.Data.Key.Vk = 0xE8; i.Data.Key.Extra = Keyboard.Mine; var u = i; u.Data.Key.Flags = 2; Native.SendInput(2, new[] { i, u }, Marshal.SizeOf(typeof(Native.INPUT))); Native.SetForegroundWindow(h); }
    static int failures; static Rewriter rewriter;
    static void Is(string name, string got, string want) { bool ok = got == want; if (!ok) failures++; Console.WriteLine((ok ? "ok   " : "FAIL ") + name + ": '" + got + "'" + (ok ? "" : " expected '" + want + "'")); }
    static void Pump(int ms) { var s = Stopwatch.StartNew(); while (s.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(4); } }
    static bool Until(Func<bool> done, int ms) { var s = Stopwatch.StartNew(); while (!done()) { if (s.ElapsedMilliseconds > ms) return false; Pump(30); } return true; }
    static string Settled(Func<string> read, string want) { Until(() => read() == want, 2000); return read(); }
    static string Name(IntPtr h) { var s = new StringBuilder(2000); GetWindowText(h, s, 2000); return s.ToString(); }
    static void Send(IntPtr target, string text, ushort vk) {
        if (Native.GetForegroundWindow() != target) throw new Exception("another window came forward (" + Name(Native.GetForegroundWindow()).Length + " letters in its title)");
        var list = new List<Native.INPUT>(); Action<ushort, ushort, uint> add = (v, c, f) => { var i = new Native.INPUT(); i.Type = 1; i.Data.Key.Vk = v; i.Data.Key.Scan = c; i.Data.Key.Flags = f; i.Data.Key.Extra = Keyboard.Mine; list.Add(i); };
        foreach (char c in text) { add(0, c, 4); add(0, c, 6); } if (vk != 0) { add(vk, 0, 0); add(vk, 0, 2); }
        Native.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(Native.INPUT))); Pump(200); }
    static T See<T>(Func<System.Windows.Window, T> f) { var w = rewriter.Window; if (w == null) return default(T); return (T)w.Dispatcher.Invoke((Func<T>)delegate { return rewriter.Window == null ? default(T) : f(rewriter.Window); }); }
    static string Main_() { return See(w => (string)((System.Windows.Controls.Button)w.FindName("Main")).Content) ?? ""; }
    static bool Ready() { return See(w => ((System.Windows.Controls.Button)w.FindName("Main")).IsEnabled); }
    static IntPtr Panel() { return See(w => new System.Windows.Interop.WindowInteropHelper(w).Handle); }
    static bool Open(string where) { rewriter.Start(); bool ok = Until(() => rewriter.Window != null && Main_() != "" && Native.GetForegroundWindow() == Panel(), 5000); if (!ok) { failures++; Console.WriteLine("FAIL " + where + " window did not come forward"); } return ok; }
    static void Suite(string where, IntPtr target, Func<string> read, Action clear, Action selectEnd) {
        clear(); Send(target, "helo wrld", 0); if (!Open(where)) return; Is(where + " offers", Main_(), "Rewrite"); Send(Panel(), "", 13); Until(() => Main_() == "Replace" && Ready(), 5000); Send(Panel(), "", 13); Until(() => rewriter.Window == null, 5000); Pump(200); Is(where + " whole text replaced", Settled(read, "HELO WRLD"), "HELO WRLD"); Send(target, "!", 0); Is(where + " caret after it", Settled(read, "HELO WRLD!"), "HELO WRLD!");
        clear(); Send(target, "one two", 0); if (!Open(where)) return; PostMessage(Panel(), 0x10, IntPtr.Zero, IntPtr.Zero); Until(() => rewriter.Window == null, 3000); Pump(1000); Send(target, "x", 0); Is(where + " closing the window keeps the text", Settled(read, "one twox"), "one twox");
        clear(); Send(target, "one two", 0); if (!Open(where)) return; Send(Panel(), "", 0x1B); Until(() => rewriter.Window == null, 3000); Pump(400); Send(target, "x", 0); Is(where + " cancel keeps the text", Settled(read, "one twox"), "one twox");
        clear(); Send(target, "one two", 0); selectEnd(); if (!Open(where)) return; Send(Panel(), "", 13); Until(() => Main_() == "Replace" && Ready(), 5000); Send(Panel(), "", 13); Until(() => rewriter.Window == null, 5000); Pump(200); Is(where + " only the selection replaced", Settled(read, "one TWO"), "one TWO");
        clear(); if (!Open(where)) return; Is(where + " empty box", Main_(), "OK"); Send(Panel(), "", 13); Until(() => rewriter.Window == null, 3000); Pump(200); }
    static void Shift(IntPtr target, int left) { var list = new List<Native.INPUT>(); Action<ushort, uint> add = (v, f) => { var i = new Native.INPUT(); i.Type = 1; i.Data.Key.Vk = v; i.Data.Key.Flags = f; i.Data.Key.Extra = Keyboard.Mine; list.Add(i); }; add(0x10, 0); for (int i = 0; i < left; i++) { add(0x25, 1); add(0x25, 3); } add(0x10, 2); if (Native.GetForegroundWindow() != target) throw new Exception("another window came forward"); Native.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(Native.INPUT))); Pump(150); }
    static void Serve(TcpListener l) { while (true) using (var c = l.AcceptTcpClient()) try { var s = c.GetStream(); var b = new byte[65536]; string all = ""; while (all.IndexOf("</text>") < 0 && all.IndexOf("\\u003c/text\\u003e") < 0) { int n = s.Read(b, 0, b.Length); if (n == 0) break; all += Encoding.UTF8.GetString(b, 0, n); }
        int at = all.LastIndexOf("text\\u003e\\n", all.LastIndexOf("\\n\\u003c/text")); string text = all.Substring(at + 12, all.LastIndexOf("\\n\\u003c/text") - at - 12).ToUpper(); var o = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\ndata: {\"choices\":[{\"delta\":{\"content\":\"" + text + "\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n"); s.Write(o, 0, o.Length); } catch (IOException) { } }
    [STAThread] static int Main(string[] a) {
        AppContext.SetSwitch("Switch.System.Windows.Forms.DoNotSupportSelectAllShortcutInMultilineTextBox", false); /* Ctrl+A */ Console.OutputEncoding = Encoding.UTF8; string folder = Path.Combine(Path.GetTempPath(), "endless-write-rewrite"); Directory.CreateDirectory(folder); string file = Path.Combine(folder, "settings.txt"); File.Delete(file);
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); new Thread(() => Serve(l)) { IsBackground = true }.Start(); var settings = new Settings(file); settings.AiService = "local"; settings.AiAddress = "http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port; settings.SetAiModel(AiService.Local, "pretend"); rewriter = new Rewriter(settings, delegate { }, delegate { });
        IntPtr before = Native.GetForegroundWindow(), chrome = IntPtr.Zero; var clip = Passage.Save(); Form f = null;
        try { Passage.Put("keep me", true);
            f = new Form { Text = "EWTEST box", Width = 700, Height = 300, StartPosition = FormStartPosition.CenterScreen }; var box = new TextBox { Multiline = true, Font = new Font("Segoe UI", 14), Top = 20, Left = 20, Width = 640, Height = 100 }; var pw = new TextBox { UseSystemPasswordChar = true, Top = 140, Left = 20, Width = 300 }; f.Controls.Add(box); f.Controls.Add(pw); IntPtr target = IntPtr.Zero; Form form = f;
            var ui = new Thread(() => { form.Shown += delegate { target = form.Handle; form.Activate(); box.Focus(); }; Application.Run(form); }) { IsBackground = true }; ui.SetApartmentState(ApartmentState.STA); ui.Start(); Until(() => target != IntPtr.Zero, 5000); Front(target); Pump(500);
            Suite("box", target, () => (string)form.Invoke((Func<string>)(() => box.Text)), () => form.Invoke((Action)(() => { box.Clear(); box.Focus(); })), () => Shift(target, 3));
            form.Invoke((Action)(() => { pw.Text = "hush"; pw.Focus(); })); Pump(200); if (Open("password")) { Is("password box is refused", See(w => ((System.Windows.Controls.TextBlock)w.FindName("Note")).Text), "This is a password box, so it was not read."); Send(Panel(), "", 13); Until(() => rewriter.Window == null, 3000); } form.Invoke((Action)form.Close);
            Process.Start(new ProcessStartInfo(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "--user-data-dir=\"" + Path.Combine(folder, "chrome") + "\" --no-first-run --no-default-browser-check --disable-sync --window-size=900,560 --app=" + new Uri(Path.GetFullPath(a[0])).AbsoluteUri) { UseShellExecute = false });
            if (!Until(() => { EnumWindows((h, p) => { if (IsWindowVisible(h) && Name(h).StartsWith("EWTEST|")) chrome = h; return true; }, IntPtr.Zero); return chrome != IntPtr.Zero; }, 15000)) throw new Exception("Chrome did not open"); Pump(1000); Front(chrome); Pump(700);
            Suite("chrome", chrome, () => { string t = Name(chrome); int x = t.IndexOf('|'), y = t.LastIndexOf('|'); return y > x ? t.Substring(x + 1, y - x - 1) : ""; }, () => Send(chrome, "", 13), () => Shift(chrome, 3));
            Is("clipboard is put back", Clipboard.GetText(), "keep me");
        } catch (Exception e) { failures++; Console.WriteLine("STOPPED " + e.Message + " | " + See(w => ((System.Windows.Controls.TextBlock)w.FindName("Note")).Text + " | " + ((System.Windows.Controls.TextBox)w.FindName("Draft")).Text)); }
        finally { if (chrome != IntPtr.Zero) PostMessage(chrome, 0x10, IntPtr.Zero, IntPtr.Zero); if (f != null && f.IsHandleCreated) f.BeginInvoke((Action)f.Close); Passage.Restore(clip); Front(before); }
        Console.WriteLine(failures == 0 ? "PASS rewrite" : failures + " FAILED"); return failures; }
} }

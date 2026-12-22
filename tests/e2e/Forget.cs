// Windows learns words typed in the test windows. "Forget snapshot F" saves the learned list before a run;
// "Forget clean F" removes test words that were not in it. Nothing else is touched.
using System; using System.Collections.Generic; using System.IO; using System.Runtime.InteropServices; using System.Text;
static class Forget {
    static readonly string Dic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Spelling\en-US\default.dic");
    static readonly string[] TestWords = "becuse becuseee helo wrld tommorow recieve shoul hlo helox".Split(' ');
    static int Main(string[] a) {
        if (a[0] == "snapshot") { File.WriteAllText(a[1], File.Exists(Dic) ? File.ReadAllText(Dic, Encoding.Unicode) : ""); return 0; }
        var before = new HashSet<string>(File.ReadAllLines(a[1])); var factory = (IFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")));
        var checker = (IChecker2)factory.Create("en-US"); int n = 0;
        foreach (string line in File.ReadAllLines(Dic, Encoding.Unicode)) if (!before.Contains(line) && Array.IndexOf(TestWords, line) >= 0) { checker.Remove(line); n++; Console.WriteLine("forgot " + line); }
        Console.WriteLine("removed " + n + " test words from the Windows dictionary"); return 0; }
    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IFactory { void a(); void b(); [return: MarshalAs(UnmanagedType.IUnknown)] object Create([MarshalAs(UnmanagedType.LPWStr)] string tag); }
    [ComImport, Guid("E7ED1C71-87F7-4378-A840-C9200DACEE47"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IChecker2 { void m1(); void m2(); void m3(); void m4(); void m5(); void m6(); void m7(); void m8(); void m9(); void m10(); void m11(); void m12(); void m13(); void m14(); void Remove([MarshalAs(UnmanagedType.LPWStr)] string word); }
}

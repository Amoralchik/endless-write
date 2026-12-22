// Checks, without any window, that key presses on each installed layout are read as the right letters.
using System; using System.Runtime.InteropServices; using System.Text; using System.Windows.Forms;
namespace Endless { static class LayoutTests {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScanEx(char c, IntPtr layout);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyEx(uint c, uint t, IntPtr layout);
    static int Main() {
        Console.OutputEncoding = Encoding.UTF8; int failures = 0;
        foreach (InputLanguage l in InputLanguage.InstalledInputLanguages) {
            string code = Keyboard.LanguageOf(l.Handle), text = code == "ru" ? "здравствуйте мир ЫЭ" : code == "uk" ? "дякую їжак Єґ" : "hello World";
            Typing typing = new Typing(); typing.Reset(true, false); string read = "";
            foreach (char c in text) {
                short k = VkKeyScanEx(c, l.Handle); if (k == -1) { read += "?"; continue; }
                byte[] state = new byte[256]; if ((k & 0x100) != 0) state[0x10] = 0x80; if ((k & 0x200) != 0) state[0x11] = 0x80; if ((k & 0x400) != 0) state[0x12] = 0x80;
                uint vk = (uint)(k & 255); string got = Keyboard.Read(vk, MapVirtualKeyEx(vk, 0, l.Handle), state, l.Handle); read += got; foreach (char g in got) typing.Type(g);
            }
            bool ok = read == text; if (!ok) failures++; Console.WriteLine((ok ? "ok   " : "FAIL ") + l.Culture.Name + " as " + code + ": " + read + ", current word: " + typing.Take().Word);
        }
        Console.WriteLine(failures == 0 ? "PASS layouts" : failures + " FAILED"); return failures;
    } } }

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Endless
{
    /// <summary>The spell checker built into Windows 8+. Offline; one instance per language.</summary>
    internal sealed class Speller
    {
        private readonly ISpellChecker checker;
        internal readonly string Language;
        private HashSet<string> learned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private DateTime learnedAt;

        private Speller(ISpellChecker checker, string language)
        {
            this.checker = checker;
            Language = language;
        }

        /// <summary>Returns null when Windows has no dictionary for the language.</summary>
        internal static Speller Create(params string[] tags)
        {
            try
            {
                Type type = Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"));
                ISpellCheckerFactory factory = (ISpellCheckerFactory)Activator.CreateInstance(type);
                foreach (string tag in tags)
                    if (factory.IsSupported(tag) != 0) return new Speller(factory.CreateSpellChecker(tag), tag);
            }
            catch (COMException) { }
            catch (InvalidCastException) { }
            return null;
        }

        internal bool IsCorrect(string word)
        {
            object error;
            return checker.Check(word).Next(out error) != 0 || error == null;
        }

        /// <summary>
        /// Windows adds words that are typed often to the user's dictionary by itself, so habitual typos
        /// end up "correct". Words in that list deserve a second look.
        /// </summary>
        internal bool OnlyLearned(string word)
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft\\Spelling");
            // Windows keeps one list for the region ("ru-RU") and one for the language ("ru").
            string path = Path.Combine(root, Language + "\\default.dic");
            string general = Path.Combine(root, Language.Substring(0, 2) + "\\default.dic");
            try
            {
                DateTime written = File.GetLastWriteTimeUtc(path), other = File.GetLastWriteTimeUtc(general);
                if (other > written) written = other;
                if (written != learnedAt)
                {
                    HashSet<string> fresh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string list in new string[] { path, general })
                        if (File.Exists(list))
                            foreach (string line in File.ReadAllLines(list, System.Text.Encoding.Unicode)) fresh.Add(line.Trim());
                    learned = fresh;
                    learnedAt = written;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return learned.Contains(word);
        }

        internal List<string> Suggest(string word, int limit)
        {
            List<string> result = new List<string>();
            IEnumString items = checker.Suggest(word);
            IntPtr text;
            while (result.Count < limit && items.Next(1, out text, IntPtr.Zero) == 0)
            {
                result.Add(Marshal.PtrToStringUni(text));
                Marshal.FreeCoTaskMem(text);
            }
            return result;
        }

        [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISpellCheckerFactory
        {
            IEnumString get_SupportedLanguages();
            int IsSupported([MarshalAs(UnmanagedType.LPWStr)] string tag);
            ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string tag);
        }

        [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISpellChecker
        {
            [return: MarshalAs(UnmanagedType.LPWStr)] string get_LanguageTag();
            IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
            IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
        }

        [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumSpellingError
        {
            [PreserveSig] int Next([MarshalAs(UnmanagedType.IUnknown)] out object error);
        }

        [ComImport, Guid("00000101-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumString
        {
            [PreserveSig] int Next(int count, out IntPtr text, IntPtr fetched);
        }
    }
}

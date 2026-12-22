using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace Endless
{
    internal sealed class LanguageInfo
    {
        internal readonly string Code, Name, Tag;
        internal LanguageInfo(string code, string name, string tag) { Code = code; Name = name; Tag = tag; }
        internal bool BuiltIn { get { return Code == "en" || Code == "ru" || Code == "uk"; } }
    }

    /// <summary>Languages that can be added. The only code that uses the network, and only when asked to.</summary>
    internal sealed class Packs
    {
        private const string Source = "https://raw.githubusercontent.com/hermitdave/FrequencyWords/master/content/2018/{0}/{0}_50k.txt";
        private const int MaxBytes = 8 * 1024 * 1024;

        internal static readonly LanguageInfo[] All = new LanguageInfo[]
        {
            new LanguageInfo("en", "English", "en-US"), new LanguageInfo("ru", "Russian", "ru-RU"), new LanguageInfo("uk", "Ukrainian", "uk-UA"),
            new LanguageInfo("bg", "Bulgarian", "bg-BG"), new LanguageInfo("ca", "Catalan", "ca-ES"), new LanguageInfo("hr", "Croatian", "hr-HR"),
            new LanguageInfo("cs", "Czech", "cs-CZ"), new LanguageInfo("da", "Danish", "da-DK"), new LanguageInfo("nl", "Dutch", "nl-NL"),
            new LanguageInfo("et", "Estonian", "et-EE"), new LanguageInfo("fi", "Finnish", "fi-FI"), new LanguageInfo("fr", "French", "fr-FR"),
            new LanguageInfo("de", "German", "de-DE"), new LanguageInfo("el", "Greek", "el-GR"), new LanguageInfo("hu", "Hungarian", "hu-HU"),
            new LanguageInfo("id", "Indonesian", "id-ID"), new LanguageInfo("it", "Italian", "it-IT"), new LanguageInfo("lv", "Latvian", "lv-LV"),
            new LanguageInfo("lt", "Lithuanian", "lt-LT"), new LanguageInfo("mk", "Macedonian", "mk-MK"), new LanguageInfo("no", "Norwegian", "nb-NO"),
            new LanguageInfo("pl", "Polish", "pl-PL"), new LanguageInfo("pt", "Portuguese", "pt-PT"), new LanguageInfo("pt_br", "Portuguese (Brazil)", "pt-BR"),
            new LanguageInfo("ro", "Romanian", "ro-RO"), new LanguageInfo("sr", "Serbian (Latin)", "sr-Latn-RS"), new LanguageInfo("sk", "Slovak", "sk-SK"),
            new LanguageInfo("sl", "Slovenian", "sl-SI"), new LanguageInfo("es", "Spanish", "es-ES"), new LanguageInfo("sv", "Swedish", "sv-SE"),
            new LanguageInfo("tr", "Turkish", "tr-TR")
        };

        internal static LanguageInfo Find(string code)
        {
            foreach (LanguageInfo language in All) if (language.Code == code) return language;
            return null;
        }

        internal readonly string Folder;
        internal Packs(string folder) { Folder = folder; }

        private string PathOf(string code) { return Path.Combine(Folder, code + ".txt"); }
        internal bool Has(string code) { return File.Exists(PathOf(code)); }

        internal void Remove(string code)
        {
            // Only ever deletes a file this class made: the code must be one from the list above.
            if (Find(code) != null) File.Delete(PathOf(code));
        }

        /// <summary>Downloads, checks and installs a word list. Takes a few seconds; throws with a readable message.</summary>
        /// <returns>The number of words.</returns>
        internal int Download(LanguageInfo language)
        {
            Directory.CreateDirectory(Folder);
            string raw = PathOf(language.Code) + ".download", clean = PathOf(language.Code) + ".new";
            try
            {
                Fetch(String.Format(Source, language.Code), raw);
                int words = Clean(raw, clean, language.Tag);
                if (words < 1000) throw new InvalidDataException("The downloaded list was incomplete. Try again later.");
                if (File.Exists(PathOf(language.Code))) File.Delete(PathOf(language.Code));
                File.Move(clean, PathOf(language.Code));
                return words;
            }
            catch (WebException) { throw new InvalidDataException("Download failed. Check your internet connection and try again."); }
            finally
            {
                if (File.Exists(raw)) File.Delete(raw);
                if (File.Exists(clean)) File.Delete(clean);
            }
        }

        private static void Fetch(string address, string target)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address);
            request.UserAgent = "EndlessWrite";
            request.Timeout = request.ReadWriteTimeout = 20000;
            using (WebResponse response = request.GetResponse())
            using (Stream from = response.GetResponseStream())
            using (FileStream to = File.Create(target))
            {
                byte[] buffer = new byte[65536];
                int read, total = 0;
                while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > MaxBytes) throw new InvalidDataException("The downloaded list was unexpectedly large, so it was not used.");
                    to.Write(buffer, 0, read);
                }
            }
        }

        /// <summary>
        /// The raw lists come from film subtitles. Keeps what the Windows spell checker accepts, or only the
        /// more frequent words when Windows lacks the language, and scales counts so languages can be compared.
        /// </summary>
        internal static int Clean(string source, string target, string tag)
        {
            Speller speller = Speller.Create(tag);
            List<string> output = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            double scale = 0;
            int rank = 0;
            foreach (string line in File.ReadLines(source, Encoding.UTF8))
            {
                int space = line.IndexOf(' ');
                double count;
                if (space <= 0 || !Double.TryParse(line.Substring(space + 1), out count) || count <= 0) continue;
                rank++;
                if (scale == 0) scale = 2e7 / count;
                string word = line.Substring(0, space).Replace('\u2019', '\'');
                if (!PersonalWords.IsWord(word) || (word.Length == 1 && rank > 150)) continue;
                if (speller == null) { if (count < 20) continue; }
                else if (!speller.IsCorrect(word))
                {
                    word = Char.ToUpper(word[0]) + word.Substring(1);
                    if (!speller.IsCorrect(word)) continue;
                }
                if (speller != null && speller.OnlyLearned(word)) continue;
                if (seen.Add(word)) output.Add(word + " " + (count * scale).ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            }
            File.WriteAllLines(target, output.ToArray(), new UTF8Encoding(false));
            return output.Count;
        }
    }
}

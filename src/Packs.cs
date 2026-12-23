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
        private readonly string data;

        /// <param name="data">Where the word lists that come with the app are.</param>
        internal Packs(string folder, string data = null) { Folder = folder; this.data = data; }

        private string PathOf(string code) { return Path.Combine(Folder, code + ".txt"); }
        internal bool Has(string code) { return File.Exists(PathOf(code)); }

        internal void Remove(string code)
        {
            // Only ever deletes a file this class made: the code must be one from the list above.
            if (Find(code) == null) return;
            File.Delete(PathOf(code));
            File.Delete(PairsOf(code));
        }

        // ---- Which words follow each other -------------------------------------------------------

        /// <summary>Tests replace this with a pretend server.</summary>
        internal static string Subtitles = "https://object.pouta.csc.fi/OPUS-OpenSubtitles/{0}/mono/{1}.txt.gz";
        private const int Most = 100;

        internal string PairsOf(string code) { return Path.Combine(Folder, code + ".pairs.txt"); }
        internal bool HasPairs(string code) { return File.Exists(PairsOf(code)); }
        internal void RemovePairs(string code) { if (Find(code) != null) File.Delete(PairsOf(code)); }

        /// <summary>How much DownloadPairs reads, in millions of bytes. The files are far larger, but the beginning is enough.</summary>
        internal static int PairsSize(string code) { return code == "ca" ? 17 : code == "lv" ? 21 : code == "lt" ? 50 : Most; }

        /// <summary>
        /// Reads film subtitles while they are downloaded and keeps only which words follow each other. Takes minutes.
        /// </summary>
        /// <param name="progress">Told the percentage now and then.</param>
        /// <param name="stop">Asked now and then; the download ends quietly once it says yes.</param>
        /// <returns>The number of words with followers, or 0 when it was stopped.</returns>
        internal int DownloadPairs(LanguageInfo language, Action<int> progress, Func<bool> stop)
        {
            Directory.CreateDirectory(Folder);
            string clean = PairsOf(language.Code) + ".new";
            HttpWebRequest request = null;
            try
            {
                Vocabulary vocabulary = new Vocabulary(language.BuiltIn && data != null ? Path.Combine(data, language.Code + ".txt") : PathOf(language.Code));
                // Languages with little text in the 2018 collection have much more in the one of 2024.
                string year = "uk ca lt lv".IndexOf(language.Code) >= 0 ? "v2024" : "v2018";
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                request = (HttpWebRequest)WebRequest.Create(String.Format(Subtitles, year, language.Code));
                request.UserAgent = "EndlessWrite";
                request.Timeout = request.ReadWriteTimeout = 30000;
                using (WebResponse response = request.GetResponse())
                using (Counted counted = new Counted(response.GetResponseStream()))
                using (System.IO.Compression.GZipStream unpacked = new System.IO.Compression.GZipStream(counted, System.IO.Compression.CompressionMode.Decompress))
                using (StreamReader reader = new StreamReader(unpacked, Encoding.UTF8))
                {
                    long most = PairsSize(language.Code) * 1000000L;
                    if (response.ContentLength > 0) most = Math.Min(most, response.ContentLength);
                    int shown = -1;
                    bool stopped = false;
                    int words = Pairs.Build(delegate
                    {
                        if (stopped = stopped || stop()) return null;
                        int percent = (int)(counted.Done * 100 / most);
                        if (percent != shown) { shown = percent; progress(Math.Min(99, percent)); }
                        if (counted.Done >= most && most < response.ContentLength) return null;
                        string line = reader.ReadLine();
                        return line != null && line.Length > 2000 ? "" : line;
                    }, vocabulary, clean);
                    request.Abort(); // Otherwise closing it would first read the rest.
                    if (stopped) return 0;
                    if (words < 500) throw new InvalidDataException("There was too little text to learn from. Try again later.");
                    if (File.Exists(PairsOf(language.Code))) File.Delete(PairsOf(language.Code));
                    File.Move(clean, PairsOf(language.Code));
                    return words;
                }
            }
            catch (WebException) { throw new InvalidDataException("Download failed. Check your internet connection and try again."); }
            finally
            {
                if (request != null) request.Abort();
                if (File.Exists(clean)) File.Delete(clean);
            }
        }

        /// <summary>Counts what is read. Problems with the connection come out as WebException.</summary>
        private sealed class Counted : Stream
        {
            private readonly Stream inner;
            internal long Done;
            internal Counted(Stream inner) { this.inner = inner; }
            public override int Read(byte[] buffer, int offset, int count)
            {
                int read;
                try { read = inner.Read(buffer, offset, count); }
                catch (IOException error) { throw new WebException(error.Message, error); }
                Done += read;
                return read;
            }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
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

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Endless
{
    /// <summary>
    /// Everything the user collected and chose, in one JSON file: words, typos, shortcuts, AI styles and settings.
    /// Never the API keys. Restoring adds to what is there and deletes nothing.
    /// </summary>
    internal sealed class Backup
    {
        private const string Mark = "Endless Write backup";
        private const int Format = 1, MaxSize = 20 * 1024 * 1024;

        private List<string> settings = new List<string>();
        private readonly Dictionary<string, int> words = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<LearnedTypo> typos = new List<LearnedTypo>();
        private readonly List<string> kept = new List<string>();
        private readonly Dictionary<string, string> shortcuts = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<OwnStyle> styles = new List<OwnStyle>();

        internal static string FileName { get { return Mark + " " + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".json"; } }

        /// <summary>For example "12 words, 1 typo and 3 shortcuts".</summary>
        internal string Summary
        {
            get
            {
                List<string> parts = new List<string>();
                Count(parts, words.Count, "word");
                Count(parts, typos.Count, "typo");
                Count(parts, shortcuts.Count, "shortcut");
                Count(parts, styles.Count, "AI style");
                parts.Add("your settings");
                string last = parts[parts.Count - 1];
                parts.RemoveAt(parts.Count - 1);
                return parts.Count == 0 ? last : String.Join(", ", parts.ToArray()) + " and " + last;
            }
        }

        private static void Count(List<string> parts, int count, string name) { if (count > 0) parts.Add(count.ToString("N0") + " " + name + (count == 1 ? "" : "s")); }

        // ---- Making one -----------------------------------------------------------------------------

        internal static Backup Take(Settings settings, PersonalWords personal, Shortcuts shortcuts)
        {
            // A copy without them would look complete.
            if (!personal.Reload()) throw new IOException("your words could not be read");
            if (!personal.Typos.Load()) throw new IOException("your typos could not be read");
            if (!personal.Kept.Load()) throw new IOException("the words you brought back could not be read");
            if (!shortcuts.Reload()) throw new IOException("your shortcuts could not be read");
            if (!settings.OwnStyles.Reload()) throw new IOException("your AI styles could not be read");
            Backup backup = new Backup();
            backup.settings = settings.Lines(false);
            foreach (KeyValuePair<string, int> pair in personal.Words) backup.words[pair.Key] = pair.Value;
            backup.typos.AddRange(personal.Typos.Every());
            backup.kept.AddRange(personal.Kept.All());
            foreach (KeyValuePair<string, string> pair in shortcuts.All) backup.shortcuts[pair.Key] = pair.Value;
            backup.styles.AddRange(settings.OwnStyles.All);
            return backup;
        }

        internal void Write(string path)
        {
            Dictionary<string, object> all = new Dictionary<string, object>();
            all["app"] = Mark;
            all["format"] = Format;
            all["settings"] = settings;
            all["words"] = words;
            all["typos"] = typos.ConvertAll<object>(delegate(LearnedTypo typo) { return new object[] { typo.Typed, typo.Meant, typo.Count }; });
            all["kept"] = kept;
            all["shortcuts"] = shortcuts;
            all["styles"] = styles.ConvertAll<object>(delegate(OwnStyle style) { return new object[] { style.Name, style.Text }; });
            string temporary = path + ".new";
            File.WriteAllText(temporary, Json().Serialize(all), Encoding.UTF8);
            if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
        }

        private static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = MaxSize }; }

        // ---- Reading one ----------------------------------------------------------------------------

        /// <summary>Takes only what the app itself could have written. An InvalidDataException has a message for the user.</summary>
        internal static Backup Read(string path)
        {
            if (new FileInfo(path).Length > MaxSize) throw new InvalidDataException("This file is too large to be a backup.");
            IDictionary<string, object> all;
            try { all = Json().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as IDictionary<string, object>; }
            catch (ArgumentException) { all = null; }
            catch (InvalidOperationException) { all = null; }
            if (all == null || Get(all, "app") as string != Mark || !(Get(all, "format") is int)) throw new InvalidDataException("This is not a backup of Endless Write, or it is damaged. Nothing was changed.");
            if ((int)Get(all, "format") > Format) throw new InvalidDataException("This backup was made by a newer version. Update Endless Write first. Nothing was changed.");

            Backup backup = new Backup();
            foreach (object line in Items(all, "settings")) if (line is string) backup.settings.Add((string)line);
            foreach (KeyValuePair<string, object> pair in Pairs(all, "words"))
                if (PersonalWords.IsWord(pair.Key) && pair.Value is int) backup.words[pair.Key] = Math.Max(1, (int)pair.Value);
            foreach (object item in Items(all, "typos"))
            {
                object[] parts = item as object[];
                if (parts == null || parts.Length != 3 || !(parts[2] is int) || (int)parts[2] < 1) continue;
                string typed = parts[0] as string, meant = parts[1] as string;
                if (typed == null || meant == null || !PersonalWords.IsWord(typed) || meant.Trim().Length == 0 || meant.Length > 80 || meant.IndexOfAny(new char[] { '\r', '\n' }) >= 0) continue;
                backup.typos.Add(new LearnedTypo { Typed = typed, Meant = meant.Trim(), Count = (int)parts[2] });
            }
            foreach (object word in Items(all, "kept")) if (word is string && PersonalWords.IsWord((string)word)) backup.kept.Add((string)word);
            foreach (KeyValuePair<string, object> pair in Pairs(all, "shortcuts"))
            {
                string name = Shortcuts.Key(pair.Key), text = Shortcuts.OneLine(pair.Value as string ?? "");
                if (name.Length >= 2 && PersonalWords.IsWord(name) && text.Length > 0 && text.Length <= Shortcuts.MaxText) backup.shortcuts[name] = text;
            }
            foreach (object item in Items(all, "styles"))
            {
                object[] parts = item as object[];
                string name = parts != null && parts.Length == 2 ? OwnStyles.Tidy(parts[0] as string ?? "") : "", text = name.Length > 0 ? (parts[1] as string ?? "").Trim() : "";
                if (name.Length > 0 && name.Length <= OwnStyles.MaxName && text.Length > 0 && text.Length <= OwnStyles.MaxText) backup.styles.Add(new OwnStyle(name, text));
            }
            return backup;
        }

        private static object Get(IDictionary<string, object> all, string name)
        {
            object value;
            return all.TryGetValue(name, out value) ? value : null;
        }

        private static IEnumerable Items(IDictionary<string, object> all, string name) { return Get(all, name) as object[] ?? new object[0]; }
        private static IDictionary<string, object> Pairs(IDictionary<string, object> all, string name) { return Get(all, name) as IDictionary<string, object> ?? new Dictionary<string, object>(); }

        // ---- Putting it back ------------------------------------------------------------------------

        /// <summary>Adds everything to what is there. Where both have the same name, the backup wins.</summary>
        /// <returns>What could not be saved, or null when everything was.</returns>
        internal string Restore(Settings current, PersonalWords personal, Shortcuts texts)
        {
            personal.Merge(words);
            Dictionary<string, int> now = personal.Words;
            personal.Typos.Merge(typos.FindAll(delegate(LearnedTypo typo) { return !now.ContainsKey(typo.Typed); })); // A word is no typo.
            personal.Kept.Merge(kept);
            texts.Merge(shortcuts);
            current.OwnStyles.Merge(styles);
            current.Apply(settings);
            string problem = personal.LastError ?? personal.Typos.LastError ?? personal.Kept.LastError ?? texts.LastError ?? current.OwnStyles.LastError;
            personal.LastError = personal.Typos.LastError = personal.Kept.LastError = texts.LastError = current.OwnStyles.LastError = null;
            return problem;
        }
    }
}

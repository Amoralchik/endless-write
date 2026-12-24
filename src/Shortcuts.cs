using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Endless
{
    /// <summary>Short words that stand for a longer text, such as "addr" for an address. A plain text file.</summary>
    internal sealed class Shortcuts
    {
        internal const int MaxText = 300;

        private readonly string path;
        private readonly object gate = new object();
        // Replaced as a whole, never modified.
        private volatile Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.Ordinal);
        private DateTime loaded;

        /// <summary>Set when the shortcuts could not be saved.</summary>
        internal volatile string LastError;

        internal Shortcuts(string path)
        {
            this.path = path;
            Reload();
        }

        internal static string Key(string typed) { return typed.Trim().Replace('\u2019', '\'').ToLowerInvariant(); }

        /// <summary>One line: a line break would be typed as Enter, which sends the message in a chat.</summary>
        internal static string OneLine(string text)
        {
            StringBuilder line = new StringBuilder();
            foreach (string part in text.Split('\r', '\n'))
            {
                string piece = part.Trim();
                if (piece.Length == 0) continue;
                if (line.Length > 0) line.Append(Char.IsLetterOrDigit(line[line.Length - 1]) ? ", " : " ");
                line.Append(piece);
            }
            for (int i = 0; i < line.Length; i++) if (Char.IsControl(line[i])) line[i] = ' ';
            return line.ToString().Trim();
        }

        /// <summary>A snapshot that is never modified afterwards.</summary>
        internal Dictionary<string, string> All { get { return texts; } }

        /// <returns>The text for a word as it was typed, or null.</returns>
        internal string Find(string typed)
        {
            string text;
            if (!texts.TryGetValue(Key(typed), out text)) return null;
            if (!Char.IsUpper(typed[0])) return text;
            // "Omw" gives "On my way", but an address such as "me@example.com" stays as it is.
            int end = text.IndexOf(' ');
            foreach (char c in end < 0 ? text : text.Substring(0, end)) if (!Char.IsLower(c) && c != '\'') return text;
            return Char.ToUpperInvariant(text[0]) + text.Substring(1);
        }

        /// <summary>
        /// Whether one Backspace removes one char in every app. Not so for emoji and combined letters, so those are
        /// never put in without asking: taking them back could remove too much.
        /// </summary>
        internal static bool CanUndo(string text)
        {
            foreach (char c in text)
            {
                UnicodeCategory kind = Char.GetUnicodeCategory(c);
                if (kind == UnicodeCategory.Surrogate || kind == UnicodeCategory.Format || kind == UnicodeCategory.NonSpacingMark ||
                    kind == UnicodeCategory.SpacingCombiningMark || kind == UnicodeCategory.EnclosingMark) return false;
            }
            return true;
        }

        /// <summary>Picks up edits made outside the app.</summary>
        /// <returns>False when there are shortcuts that cannot be read.</returns>
        internal bool Reload()
        {
            lock (gate)
            {
                try
                {
                    if (path == null || !File.Exists(path)) return true;
                    DateTime written = File.GetLastWriteTimeUtc(path);
                    if (written == loaded) return true;
                    Dictionary<string, string> fresh = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        int space = line.IndexOf(' ');
                        if (space < 1 || line[0] == '#') continue;
                        string text = OneLine(line.Substring(space));
                        if (text.Length > 0) fresh[Key(line.Substring(0, space))] = text;
                    }
                    texts = fresh;
                    loaded = written;
                    return true;
                }
                catch (IOException error) { LastError = error.Message; }
                catch (UnauthorizedAccessException error) { LastError = error.Message; }
                return false;
            }
        }

        internal void Remove(string name) { Change(name, null, null); }

        /// <param name="old">Name to remove at the same time; may be null.</param>
        internal void Save(string name, string text, string old = null) { Change(old, name, text); }

        private void Change(string gone, string name, string text)
        {
            lock (gate)
            {
                if (!Reload()) return; // Saving now would lose the shortcuts that are there.
                Dictionary<string, string> next = new Dictionary<string, string>(texts, StringComparer.Ordinal);
                if (gone != null) next.Remove(Key(gone));
                if (name != null) next[Key(name)] = OneLine(text);
                Write(next);
            }
        }

        /// <summary>Adds many at once. They replace the ones with the same name.</summary>
        internal void Merge(Dictionary<string, string> more)
        {
            lock (gate)
            {
                if (!Reload()) return;
                Dictionary<string, string> next = new Dictionary<string, string>(texts, StringComparer.Ordinal);
                foreach (KeyValuePair<string, string> pair in more) next[pair.Key] = pair.Value;
                Write(next);
            }
        }

        /// <summary>Inside the lock.</summary>
        private void Write(Dictionary<string, string> next)
        {
            if (path != null)
            {
                try
                {
                    StringBuilder all = new StringBuilder("# Your shortcuts: a short word, then the text it stands for.\r\n");
                    foreach (KeyValuePair<string, string> pair in next) all.Append(pair.Key).Append(' ').Append(pair.Value).Append("\r\n");
                    string temporary = path + ".new";
                    File.WriteAllText(temporary, all.ToString(), Encoding.UTF8);
                    if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                    loaded = File.GetLastWriteTimeUtc(path);
                }
                catch (IOException error) { LastError = error.Message; return; }
                catch (UnauthorizedAccessException error) { LastError = error.Message; return; }
            }
            texts = next;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Endless
{
    /// <summary>A way of rewriting that the user described. Never modified.</summary>
    internal sealed class OwnStyle
    {
        internal readonly string Name, Text;
        internal OwnStyle(string name, string text) { Name = name; Text = text; }
        /// <summary>What Settings.AiStyle holds while this one is chosen. The built-in ones have no colon.</summary>
        internal string Id { get { return Prefix + Name; } }
        internal const string Prefix = "own:";
    }

    /// <summary>The user's own instructions for the AI, in a JSON file because they can have many lines.</summary>
    internal sealed class OwnStyles
    {
        internal const int MaxName = 24, MaxText = 4000;

        private readonly string path;
        private readonly object gate = new object();
        private volatile OwnStyle[] all = new OwnStyle[0]; // Replaced as a whole, never modified.
        private DateTime loaded;

        /// <summary>Set when they could not be read or saved.</summary>
        internal volatile string LastError;

        internal OwnStyles(string path)
        {
            this.path = path;
            Reload();
        }

        internal OwnStyle[] All { get { return all; } }

        /// <param name="id">See OwnStyle.Id.</param>
        /// <returns>Null when there is none, such as for a built-in style.</returns>
        internal OwnStyle Find(string id) { return Array.Find(all, delegate(OwnStyle style) { return style.Id == id; }); }

        internal bool Has(string name) { return Array.Exists(all, delegate(OwnStyle style) { return Same(style.Name, name); }); }

        internal static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.CurrentCultureIgnoreCase); }

        /// <summary>One line without spaces around it.</summary>
        internal static string Tidy(string name) { return String.Join(" ", name.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)); }

        /// <summary>Picks up edits made outside the app.</summary>
        /// <returns>False when there are styles that cannot be read.</returns>
        internal bool Reload()
        {
            lock (gate)
            {
                try
                {
                    if (!File.Exists(path)) return true;
                    DateTime written = File.GetLastWriteTimeUtc(path);
                    if (written == loaded) return true;
                    List<OwnStyle> fresh = new List<OwnStyle>();
                    foreach (Dictionary<string, string> item in new JavaScriptSerializer().Deserialize<List<Dictionary<string, string>>>(File.ReadAllText(path, Encoding.UTF8)) ?? new List<Dictionary<string, string>>())
                    {
                        string name, text;
                        if (item != null && item.TryGetValue("name", out name) && item.TryGetValue("instruction", out text) && !String.IsNullOrWhiteSpace(name) && !String.IsNullOrWhiteSpace(text)) fresh.Add(new OwnStyle(Tidy(name), text.Trim()));
                    }
                    all = fresh.ToArray();
                    loaded = written;
                    return true;
                }
                catch (IOException error) { LastError = error.Message; }
                catch (UnauthorizedAccessException error) { LastError = error.Message; }
                catch (ArgumentException) { LastError = "the file is damaged"; }
                catch (InvalidOperationException) { LastError = "the file is damaged"; }
                return false;
            }
        }

        /// <param name="old">Name it had until now; null for a new one.</param>
        /// <param name="at">Where to put a new one; -1 for the end.</param>
        internal bool Save(string name, string text, string old, int at = -1)
        {
            lock (gate)
            {
                if (!Reload()) return false; // Saving now would lose the ones that are there.
                List<OwnStyle> next = new List<OwnStyle>(all);
                OwnStyle fresh = new OwnStyle(Tidy(name), text.Trim());
                int place = old == null ? -1 : next.FindIndex(delegate(OwnStyle style) { return style.Name == old; });
                if (place >= 0) next[place] = fresh;
                else next.Insert(at < 0 || at > next.Count ? next.Count : at, fresh);
                return Write(next);
            }
        }

        internal bool Remove(string name)
        {
            lock (gate)
            {
                if (!Reload()) return false;
                List<OwnStyle> next = new List<OwnStyle>(all);
                next.RemoveAll(delegate(OwnStyle style) { return style.Name == name; });
                return Write(next);
            }
        }

        /// <summary>Adds many at once. They replace the ones with the same name.</summary>
        internal bool Merge(List<OwnStyle> more)
        {
            lock (gate)
            {
                if (!Reload()) return false;
                List<OwnStyle> next = new List<OwnStyle>(all);
                foreach (OwnStyle style in more)
                {
                    int place = next.FindIndex(delegate(OwnStyle old) { return Same(old.Name, style.Name); });
                    if (place >= 0) next[place] = style; else next.Add(style);
                }
                return Write(next);
            }
        }

        private bool Write(List<OwnStyle> next)
        {
            List<Dictionary<string, string>> items = new List<Dictionary<string, string>>();
            foreach (OwnStyle style in next)
            {
                Dictionary<string, string> item = new Dictionary<string, string>();
                item["name"] = style.Name;
                item["instruction"] = style.Text;
                items.Add(item);
            }
            try
            {
                string temporary = path + ".new";
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(items), Encoding.UTF8);
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                loaded = File.GetLastWriteTimeUtc(path);
                all = next.ToArray();
                return true;
            }
            catch (IOException error) { LastError = error.Message; }
            catch (UnauthorizedAccessException error) { LastError = error.Message; }
            return false;
        }
    }
}

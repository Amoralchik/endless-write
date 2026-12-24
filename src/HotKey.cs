using System;

namespace Endless
{
    /// <summary>Keys that work in every app, such as Ctrl+Alt+O. Never modified.</summary>
    internal sealed class HotKey
    {
        internal const uint Alt = 1, Ctrl = 2, Shift = 4, NoRepeat = 0x4000;
        internal const string Rule = "Hold at least two of Ctrl, Alt and Shift, and press a letter, a digit, or F1 to F11.";
        internal static readonly HotKey Toggle = new HotKey(Ctrl | Alt, 'O'), Rewrite = new HotKey(Ctrl | Alt, 'I'), Check = new HotKey(Ctrl | Alt, 'F');

        /// <summary>1 turns suggestions on or off, 2 rewrites, 3 checks a message.</summary>
        internal const int Jobs = 3;

        internal readonly uint Modifiers, Vk;

        private HotKey(uint modifiers, uint vk) { Modifiers = modifiers; Vk = vk; }

        /// <returns>Null for keys that people need for something else, such as Ctrl+C.</returns>
        internal static HotKey From(uint modifiers, uint vk)
        {
            bool two = modifiers == (Ctrl | Alt) || modifiers == (Ctrl | Shift) || modifiers == (Alt | Shift) || modifiers == (Ctrl | Alt | Shift);
            // Windows keeps F12 for debuggers.
            bool usable = (vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9') || (vk >= 0x70 && vk <= 0x7A);
            return two && usable ? new HotKey(modifiers, vk) : null;
        }

        /// <returns>Null when it is not a valid combination.</returns>
        internal static HotKey Parse(string text)
        {
            string[] parts = text.Split('+');
            uint modifiers = 0, vk = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim().ToUpperInvariant();
                uint number;
                if (part == "CTRL") modifiers |= Ctrl;
                else if (part == "ALT") modifiers |= Alt;
                else if (part == "SHIFT") modifiers |= Shift;
                else if (vk != 0) return null;
                else if (part.Length == 1) vk = part[0];
                else if (part.StartsWith("F") && UInt32.TryParse(part.Substring(1), out number) && number >= 1 && number <= 11) vk = 0x6F + number;
                else return null;
            }
            return From(modifiers, vk);
        }

        internal bool Same(HotKey other) { return Modifiers == other.Modifiers && Vk == other.Vk; }

        public override string ToString()
        {
            return ((Modifiers & Ctrl) != 0 ? "Ctrl+" : "") + ((Modifiers & Alt) != 0 ? "Alt+" : "") + ((Modifiers & Shift) != 0 ? "Shift+" : "") +
                (Vk >= 0x70 ? "F" + (Vk - 0x6F) : ((char)Vk).ToString());
        }
    }
}

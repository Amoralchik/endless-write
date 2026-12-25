using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Endless
{
    /// <summary>
    /// What a screen reader finds in the strip, which is only a picture: a list with the words.
    /// The strip never has the keyboard, so screen readers also have to be told when something in it changes.
    /// </summary>
    internal sealed class Spoken : Control.ControlAccessibleObject
    {
        private const uint LiveRegionChanged = 0x8019;
        private const int Client = -4;
        private static readonly Guid LiveSetting = new Guid("C12BCD8E-2A8E-4950-8AE7-3625111D58EB");

        private readonly Popup strip;

        internal Spoken(Popup strip) : base(strip) { this.strip = strip; }

        public override AccessibleRole Role { get { return AccessibleRole.List; } }
        public override string Name { get { return strip.Text; } set { } }
        public override int GetChildCount() { return strip.ChoiceCount; }
        public override AccessibleObject GetChild(int index) { return index >= 0 && index < strip.ChoiceCount ? new Choice(this, strip, index) : null; }
        public override AccessibleObject GetSelected() { return GetChild(strip.Chosen); }

        public override AccessibleObject HitTest(int x, int y)
        {
            for (int i = 0; i < strip.ChoiceCount; i++) if (strip.ChoiceBounds(i).Contains(x, y)) return GetChild(i);
            return Bounds.Contains(x, y) ? this : null;
        }

        /// <summary>One word of the strip.</summary>
        private sealed class Choice : AccessibleObject
        {
            private readonly Spoken list;
            private readonly Popup strip;
            private readonly int index;

            internal Choice(Spoken list, Popup strip, int index) { this.list = list; this.strip = strip; this.index = index; }

            public override AccessibleRole Role { get { return AccessibleRole.ListItem; } }
            public override string Name { get { return strip.ChoiceName(index); } set { } }
            public override AccessibleObject Parent { get { return list; } }
            public override Rectangle Bounds { get { return strip.ChoiceBounds(index); } }
            public override AccessibleStates State { get { return AccessibleStates.Selectable | (index == strip.Chosen ? AccessibleStates.Selected : AccessibleStates.None); } }
            public override string KeyboardShortcut { get { return strip.ChoiceKeys(index); } }
            public override string DefaultAction { get { return "Take"; } }
            public override void DoDefaultAction() { strip.Take(index); }

            public override AccessibleObject Navigate(AccessibleNavigation direction)
            {
                if (direction == AccessibleNavigation.Next || direction == AccessibleNavigation.Right) return list.GetChild(index + 1);
                if (direction == AccessibleNavigation.Previous || direction == AccessibleNavigation.Left) return list.GetChild(index - 1);
                return null;
            }
        }

        /// <summary>The words to say for the strip as it is now.</summary>
        /// <param name="index">The highlighted choice.</param>
        /// <param name="hint">The key that takes it, or null.</param>
        internal static string Describe(Offer offer, int index, bool choosing, string hint)
        {
            string text = Label(offer, index);
            if (!choosing && !String.IsNullOrEmpty(hint)) text += ", " + (hint == "\u2192" ? "Right arrow" : hint);
            if (offer.Count > 1) text += ", " + (index + 1) + " of " + offer.Count;
            return !choosing && offer.Notice != null ? text + ", " + offer.Notice : text;
        }

        internal static string Label(Offer offer, int index)
        {
            return index < offer.Words.Length ? offer.Words[index] : "Add \u201C" + offer.Word + "\u201D";
        }

        /// <summary>
        /// A label nobody sees, inside the strip. Windows takes the mark for texts that are read out when they change
        /// only on a window that does not describe itself, so the strip cannot carry it.
        /// </summary>
        internal sealed class Voice : NativeWindow
        {
            internal Voice(IntPtr strip)
            {
                CreateParams label = new CreateParams();
                label.ClassName = "STATIC";
                label.Parent = strip;
                label.Style = 0x40000000 | 0x10000000 | 0x80; // Child, visible, and an ampersand is only an ampersand.
                label.Width = label.Height = 1;
                CreateHandle(label);
                try
                {
                    IAccPropServices services = (IAccPropServices)new AccPropServices();
                    services.SetHwndProp(Handle, unchecked((uint)Client), 0, LiveSetting, 1); // Polite: does not cut off other speech.
                    Marshal.ReleaseComObject(services);
                }
                catch (COMException error) { Log.Error("live region", error); }
            }

            /// <summary>Screen readers read this. Nothing happens when none is running.</summary>
            internal void Say(string text)
            {
                SetWindowText(Handle, text);
                NotifyWinEvent(LiveRegionChanged, Handle, Client, 0);
            }
        }

        [DllImport("user32.dll")] private static extern void NotifyWinEvent(uint evt, IntPtr window, int obj, int child);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetWindowText(IntPtr window, string text);

        [ComImport, Guid("B5F8350B-0548-48B1-A6EE-88BD00B4A5E7")]
        private class AccPropServices { }

        [ComImport, Guid("6E26E776-04F0-495D-80E4-3330352E3169"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAccPropServices
        {
            void SetPropValue(IntPtr id, uint length, Guid property, [MarshalAs(UnmanagedType.Struct)] object value);
            void SetPropServer(IntPtr id, uint length, IntPtr properties, int count, IntPtr server, int scope);
            void ClearProps(IntPtr id, uint length, IntPtr properties, int count);
            void SetHwndProp(IntPtr window, uint obj, uint child, Guid property, [MarshalAs(UnmanagedType.Struct)] object value);
        }
    }
}

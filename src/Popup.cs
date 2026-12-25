using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Endless
{
    internal sealed class Theme
    {
        internal static readonly Color Brand = Color.FromArgb(93, 95, 239);
        internal Color Back, Border, Text, Muted, Accent, OnAccent, Hover;
        internal bool HighContrast;          // The colours come from Windows, and shades alone must not mean anything.

        internal const string Windows = "windows", Light = "light", Dark = "dark", Violet = "violet";
        internal static readonly string[] Modes = new string[] { Windows, Light, Dark };

        /// <summary>Colours to choose from. White text is easy to read on each, and each stands out on light and dark.</summary>
        internal static readonly Dictionary<string, Color> Colours = new Dictionary<string, Color>
        {
            { Violet, Brand }, { "purple", Color.FromArgb(143, 69, 224) }, { "blue", Color.FromArgb(36, 113, 196) }, { "teal", Color.FromArgb(11, 122, 110) },
            { "green", Color.FromArgb(46, 125, 50) }, { "orange", Color.FromArgb(184, 90, 10) }, { "red", Color.FromArgb(209, 52, 56) }, { "pink", Color.FromArgb(201, 63, 119) }
        };

        /// <summary>Whose choice of theme and colour everything follows. Without it: the theme of Windows, in violet.</summary>
        internal static volatile Settings Choice;

        internal static Theme Current()
        {
            // Whoever needs a contrast theme needs it here too, whatever is chosen in our settings.
            if (Native.HighContrast()) return Contrasting(Native.SystemColour(5), Native.SystemColour(8), Native.SystemColour(13), Native.SystemColour(14));
            Settings choice = Choice;
            string mode = choice == null ? Windows : choice.Theme, colour = choice == null ? Violet : choice.Colour;
            bool light = mode == Windows ? Read(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) != 0 : mode == Light;
            return Make(light, colour == Windows ? WindowsColour() : Colours[colour]);
        }

        /// <summary>For the contrast themes of Windows: only their own colours, and no softer text.</summary>
        internal static Theme Contrasting(Color back, Color text, Color accent, Color onAccent)
        {
            Theme t = new Theme();
            t.HighContrast = true;
            t.Back = back;
            t.Border = t.Text = t.Muted = text;
            t.Accent = accent;
            t.OnAccent = onAccent;
            t.Hover = Color.FromArgb(40, text);
            return t;
        }

        /// <summary>The accent colour chosen in Windows settings.</summary>
        internal static Color WindowsColour()
        {
            int value = Read(@"Software\Microsoft\Windows\DWM", "AccentColor", 0); // Alpha, blue, green, red.
            return value == 0 ? Brand : Color.FromArgb(value & 255, value >> 8 & 255, value >> 16 & 255);
        }

        private static int Read(string key, string name, int otherwise)
        {
            try
            {
                object value = Registry.GetValue(@"HKEY_CURRENT_USER\" + key, name, otherwise);
                return value is int ? (int)value : otherwise;
            }
            catch (System.Security.SecurityException) { return otherwise; }
            catch (System.IO.IOException) { return otherwise; }
        }

        /// <summary>How well one colour can be seen on another, from 1 to 21, as WCAG counts it.</summary>
        internal static double Contrast(Color a, Color b)
        {
            double x = Luminance(a) + 0.05, y = Luminance(b) + 0.05;
            return Math.Max(x, y) / Math.Min(x, y);
        }

        private static double Luminance(Color c) { return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B); }
        private static double Linear(byte part) { double v = part / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }

        /// <summary>Windows allows any colour, even black on a dark theme, so move it away from the background until it can be seen.</summary>
        private static Color Visible(Color colour, Color back, bool light)
        {
            int end = light ? 0 : 255;
            Color result = colour;
            for (int step = 1; step <= 20 && Contrast(result, back) < 3; step++)
                result = Color.FromArgb(colour.R + (end - colour.R) * step / 20, colour.G + (end - colour.G) * step / 20, colour.B + (end - colour.B) * step / 20);
            return result;
        }

        internal static Theme Make(bool light, Color accent)
        {
            Theme t = new Theme();
            t.Back = light ? Color.FromArgb(255, 255, 255) : Color.FromArgb(27, 28, 38);
            t.Border = light ? Color.FromArgb(40, 0, 0, 0) : Color.FromArgb(48, 255, 255, 255);
            t.Text = light ? Color.FromArgb(24, 25, 34) : Color.FromArgb(244, 244, 250);
            t.Muted = light ? Color.FromArgb(88, 91, 110) : Color.FromArgb(178, 180, 198);
            t.Hover = light ? Color.FromArgb(18, 0, 0, 0) : Color.FromArgb(28, 255, 255, 255);
            t.Accent = Visible(accent, t.Back, light);
            Color ink = Color.FromArgb(20, 20, 20);
            t.OnAccent = Contrast(ink, t.Accent) > Contrast(Color.White, t.Accent) ? ink : Color.White;
            return t;
        }
    }

    /// <summary>The strip of suggestions. Never takes the keyboard away from the app being typed in.</summary>
    internal sealed class Popup : Form
    {
        private const int Shadow = 10;

        private readonly List<Rectangle> chips = new List<Rectangle>();
        private Offer offer;
        private int highlighted, hovered = -1;
        private bool choosing, besideWindows;
        private string acceptHint;
        private bool arrowsEnter;
        private string anchorWord;
        private Rectangle anchorCaret;
        private Point anchor;
        private volatile bool visible;
        private Rectangle screenBounds;
        private int shadowNow;               // In real pixels.

        /// <summary>Typing changes the suggestions with every letter, so a screen reader only hears those that stay a moment.</summary>
        private const int Pause = 500;
        private readonly Timer quiet = new Timer();
        private Spoken.Voice voice;
        private string told;                 // What was announced last while the strip is open.

        internal event Action<Offer, int> Clicked;

        /// <summary>Whether screen readers are told what the strip shows.</summary>
        internal Func<bool> Speaks = delegate { return true; };
        /// <summary>What screen readers say for the strip; null while it is hidden.</summary>
        internal string Said { get { return offer == null ? null : Spoken.Describe(offer, highlighted, choosing, acceptHint); } }
        internal int ChoiceCount { get { return offer == null ? 0 : offer.Count; } }
        internal int Chosen { get { return highlighted; } }
        internal string ChoiceName(int index) { return index < ChoiceCount ? Spoken.Label(offer, index) : ""; }
        internal string ChoiceKeys(int index) { return offer != null && index < 3 && index < offer.Words.Length ? "Alt+" + (index + 1) : null; }

        internal Rectangle ChoiceBounds(int index)
        {
            if (index >= ChoiceCount || index >= chips.Count) return Rectangle.Empty;
            Rectangle chip = chips[index];
            chip.Offset(screenBounds.X - shadowNow, screenBounds.Y - shadowNow);
            return chip;
        }

        internal void Take(int index)
        {
            Action<Offer, int> handler = Clicked;
            if (index >= 0 && index < ChoiceCount && handler != null) handler(offer, index);
        }

        internal Popup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "Endless Write suggestions";
            quiet.Interval = Pause;
            quiet.Tick += delegate { Tell(); };
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Spoken(this); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            voice = new Spoken.Voice(Handle);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) quiet.Dispose();
            base.Dispose(disposing);
        }

        private void Tell()
        {
            quiet.Stop();
            string text = Said;
            if (text == null || text == told || !Speaks()) return;
            told = text;
            voice.Say(text);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x08000000 | 0x00080000 | 0x00000080 | 0x00000008; // no-activate, layered, tool window, topmost
                return p;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = new IntPtr(Native.MA_NOACTIVATE); return; }
            base.WndProc(ref m);
        }

        internal static bool WindowsSuggestionsOn()
        {
            object value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Input\Settings", "EnableHwkbTextPrediction", 0);
            return value is int && (int)value != 0;
        }

        /// <summary>Safe from any thread.</summary>
        internal bool Covers(Point point) { return visible && screenBounds.Contains(point); }

        internal void Present(Offer next, string hint, bool directArrows)
        {
            // Stay put while the same word grows, so the strip does not chase the caret.
            bool sameWord = visible && anchorWord != null && next.Word.StartsWith(anchorWord, StringComparison.Ordinal) &&
                            Math.Abs(next.Caret.Y - anchorCaret.Y) < 4 && next.Caret.X >= anchorCaret.X;
            offer = next;
            acceptHint = hint;
            arrowsEnter = directArrows;
            highlighted = 0;
            choosing = false;
            hovered = -1;
            if (!sameWord)
            {
                anchorWord = next.Word;
                anchorCaret = next.Caret;
                anchor = next.Caret.Location;
                besideWindows = WindowsSuggestionsOn();
            }
            Redraw();
            if (!visible)
            {
                visible = true;
                Show();
            }
            Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040);
            quiet.Stop();
            quiet.Start();
        }

        internal void Dismiss()
        {
            if (!visible) return;
            visible = false;
            quiet.Stop();
            told = null;
            anchorWord = null;
            offer = null;
            Hide();
        }

        internal void Highlight(int index)
        {
            if (offer == null) return;
            choosing = index >= 0;
            highlighted = Math.Max(0, index);
            Redraw();
            if (choosing) Tell(); // The user moved, and waits to hear where to.
        }

        private void Redraw()
        {
            float scale = Native.ScaleAt(anchor);
            using (Bitmap image = Draw(offer, highlighted, hovered, choosing, acceptHint, arrowsEnter, scale, Theme.Current(), chips))
            {
                int shadow = (int)(Shadow * scale), gap = (int)(6 * scale);
                Rectangle area = Screen.FromPoint(anchor).WorkingArea;
                int width = image.Width - 2 * shadow, height = image.Height - 2 * shadow;
                int x = Math.Max(area.Left, Math.Min(anchor.X - (int)(12 * scale), area.Right - width));
                int y = anchorCaret.Y - height - gap;
                // Windows puts its own strip above the line, so go below it while both are on.
                if ((besideWindows && anchorCaret.Bottom + gap + height <= area.Bottom) || y < area.Top) y = anchorCaret.Bottom + gap;
                screenBounds = new Rectangle(x, y, width, height);
                shadowNow = shadow;
                Upload(image, x - shadow, y - shadow);
            }
        }

        private void Upload(Bitmap image, int x, int y)
        {
            IntPtr screen = Native.GetDC(IntPtr.Zero), memory = Native.CreateCompatibleDC(screen), bitmap = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                bitmap = image.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(memory, bitmap);
                Native.POINT position = new Native.POINT(x, y), from = new Native.POINT(0, 0);
                Native.SIZE size = new Native.SIZE(image.Width, image.Height);
                Native.BlendFunction blend = new Native.BlendFunction();
                blend.Alpha = 255;
                blend.Format = 1;
                Native.UpdateLayeredWindow(Handle, screen, ref position, ref size, memory, ref from, 0, ref blend, 2);
            }
            finally
            {
                if (old != IntPtr.Zero) Native.SelectObject(memory, old);
                if (bitmap != IntPtr.Zero) Native.DeleteObject(bitmap);
                Native.DeleteDC(memory);
                Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        internal static Bitmap Draw(Offer offer, int highlighted, int hovered, bool choosing, string acceptHint, bool arrowsEnter, float scale, Theme theme, List<Rectangle> chips)
        {
            chips.Clear();
            int shadow = (int)(Shadow * scale), edge = (int)(5 * scale), chipHeight = (int)(32 * scale), side = (int)(12 * scale);
            StringFormat format = new StringFormat(StringFormat.GenericTypographic);
            format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            using (Font font = new Font("Segoe UI", 15 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font strong = new Font("Segoe UI Semibold", 15 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font small = new Font("Segoe UI", 11 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                string hint = choosing ? "Enter" : acceptHint ?? "";
                bool showHint = hint.Length > 0;
                int[] textWidths = new int[offer.Count];
                bool sideways = choosing || arrowsEnter;
                string arrows = sideways ? "\u2190 \u2192" : "\u2191";
                int arrowWidth = (int)((sideways ? 44 : 28) * scale), noticeAt = 0, hintWidth, x = shadow + edge;
                using (Bitmap probe = new Bitmap(1, 1))
                using (Graphics g = Graphics.FromImage(probe))
                {
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    hintWidth = (int)Math.Ceiling(g.MeasureString(hint, small, 1000, format).Width) + (int)(10 * scale);
                    for (int i = 0; i < offer.Count; i++)
                    {
                        textWidths[i] = (int)Math.Ceiling(g.MeasureString(Spoken.Label(offer, i), i == highlighted ? strong : font, 4000, format).Width);
                        int width = textWidths[i] + 2 * side + (showHint && i == highlighted ? hintWidth + (int)(8 * scale) - (int)(4 * scale) : 0);
                        chips.Add(new Rectangle(x, shadow + edge, width, chipHeight));
                        x += width + (int)(2 * scale);
                    }
                    if (offer.Count > 1) x += arrowWidth;
                    noticeAt = x + (int)(6 * scale);
                    if (offer.Notice != null) x = noticeAt + (int)Math.Ceiling(g.MeasureString(offer.Notice, small, 1000, format).Width) + (int)(10 * scale);
                }
                Bitmap image = new Bitmap(x - (int)(2 * scale) + edge + shadow, chipHeight + 2 * edge + 2 * shadow, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(image))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    RectangleF body = new RectangleF(shadow, shadow, image.Width - 2 * shadow, image.Height - 2 * shadow);
                    float radius = 13 * scale;
                    for (int i = shadow; i > 0; i--)
                        using (GraphicsPath path = Round(RectangleF.Inflate(new RectangleF(body.X, body.Y + 2 * scale, body.Width, body.Height), i * 0.8f, i * 0.8f), radius + i * 0.8f))
                        using (SolidBrush brush = new SolidBrush(Color.FromArgb(Math.Max(1, (int)(5 / scale)), 0, 0, 0))) g.FillPath(brush, path);
                    using (GraphicsPath path = Round(body, radius))
                    using (SolidBrush brush = new SolidBrush(theme.Back))
                    using (Pen pen = new Pen(theme.Border, Math.Max(1f, scale)))
                    {
                        g.FillPath(brush, path);
                        g.DrawPath(pen, path);
                    }
                    for (int i = 0; i < chips.Count; i++)
                    {
                        Rectangle chip = chips[i];
                        bool on = i == highlighted;
                        if (on || i == hovered)
                            using (GraphicsPath path = Round(chip, 8 * scale))
                            using (SolidBrush brush = new SolidBrush(on ? theme.Accent : theme.Hover)) g.FillPath(brush, path);
                        Color color = on ? theme.OnAccent : i >= offer.Words.Length ? theme.Muted : theme.Text;
                        Font face = on ? strong : font;
                        using (SolidBrush brush = new SolidBrush(color))
                            g.DrawString(Spoken.Label(offer, i), face, brush, chip.X + side, chip.Y + (chip.Height - face.GetHeight(g)) / 2, format);
                        if (!on || !showHint) continue;
                        float keyHeight = 17 * scale;
                        RectangleF key = new RectangleF(chip.X + side + textWidths[i] + 8 * scale, chip.Y + (chip.Height - keyHeight) / 2, hintWidth, keyHeight);
                        using (GraphicsPath path = Round(key, 4 * scale))
                        using (SolidBrush brush = new SolidBrush(Color.FromArgb(56, theme.OnAccent.GetBrightness() > 0.5f ? Color.Black : Color.White))) g.FillPath(brush, path);
                        using (SolidBrush brush = new SolidBrush(theme.OnAccent))
                            g.DrawString(hint, small, brush, key.X + 5 * scale, key.Y + (key.Height - small.GetHeight(g)) / 2, format);
                    }
                    if (offer.Count > 1)
                    {
                        // Shows which keys reach the other words.
                        float w = g.MeasureString(arrows, small, 1000, format).Width + 10 * scale, h = 17 * scale;
                        RectangleF key = new RectangleF(chips[chips.Count - 1].Right + 5 * scale, shadow + edge + (chipHeight - h) / 2, w, h);
                        using (GraphicsPath path = Round(key, 4 * scale))
                        using (SolidBrush brush = new SolidBrush(theme.Hover)) g.FillPath(brush, path);
                        using (SolidBrush brush = new SolidBrush(theme.Muted))
                            g.DrawString(arrows, small, brush, key.X + 5 * scale, key.Y + (h - small.GetHeight(g)) / 2, format);
                    }
                    if (offer.Notice != null)
                        using (SolidBrush brush = new SolidBrush(theme.Muted))
                            g.DrawString(offer.Notice, small, brush, noticeAt, shadow + edge + (chipHeight - small.GetHeight(g)) / 2, format);
                }
                format.Dispose();
                return image;
            }
        }

        internal static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            GraphicsPath path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private int ChipAt(Point p)
        {
            for (int i = 0; i < chips.Count; i++) if (chips[i].Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int over = ChipAt(e.Location);
            if (over == hovered || offer == null) return;
            hovered = over;
            Cursor = over >= 0 ? Cursors.Hand : Cursors.Default;
            Redraw();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hovered < 0 || offer == null) return;
            hovered = -1;
            Redraw();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            int index = ChipAt(e.Location);
            if (e.Button == MouseButtons.Left) Take(index);
        }
    }
}

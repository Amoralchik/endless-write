using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Endless
{
    /// <summary>What the app's windows share: a thread of their own, styles and colours.</summary>
    internal static class Ui
    {
        /// <summary>Windows live on their own threads, so they can never slow typing down.</summary>
        internal static Dispatcher Thread(string name)
        {
            Dispatcher dispatcher = null;
            using (ManualResetEvent ready = new ManualResetEvent(false))
            {
                Thread thread = new Thread(delegate()
                {
                    dispatcher = Dispatcher.CurrentDispatcher;
                    dispatcher.UnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e) { Log.Error(name, e.Exception); e.Handled = true; };
                    ready.Set();
                    Dispatcher.Run();
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.IsBackground = true;
                thread.Name = name;
                thread.Start();
                ready.WaitOne();
            }
            return dispatcher;
        }

        internal static Window Load(string name)
        {
            Window window = (Window)XamlReader.Parse(Read(name).Replace("<!--STYLES-->", Read("Styles.xaml"))
                .Replace("MOTION", SystemParameters.ClientAreaAnimation ? "0:0:0.14" : "0:0:0"));
            Paint(window, Theme.Current());
            NameSwitches(window);
            return window;
        }

        /// <summary>Screen readers do not look inside a switch with several lines: the first is its name, the second explains it.</summary>
        private static void NameSwitches(DependencyObject parent)
        {
            foreach (object child in LogicalTreeHelper.GetChildren(parent))
            {
                CheckBox box = child as CheckBox;
                StackPanel lines = box == null ? null : box.Content as StackPanel;
                if (lines != null && AutomationProperties.GetName(box).Length == 0)
                {
                    // Bound, because some of the explanations change.
                    box.SetBinding(AutomationProperties.NameProperty, new Binding("Text") { Source = lines.Children[0] });
                    if (lines.Children.Count > 1) box.SetBinding(AutomationProperties.HelpTextProperty, new Binding("Text") { Source = lines.Children[1] });
                }
                else if (child is DependencyObject) NameSwitches((DependencyObject)child);
            }
        }

        /// <summary>Room for the shadow around a window that floats next to a text, see Rewriter.xaml and Checker.xaml.</summary>
        internal const int Edge = 20;

        /// <summary>Puts a window below the text when it fits there, else above, always completely on the screen. In real pixels.</summary>
        internal static void Place(Window window, System.Drawing.Rectangle near)
        {
            IntPtr handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero || near.IsEmpty) return;
            double scale = System.Windows.Interop.HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice.M11;
            int width = (int)((window.Width - 2 * Edge) * scale), height = (int)Math.Ceiling((window.ActualHeight - 2 * Edge) * scale), edge = (int)(Edge * scale), gap = (int)(8 * scale);
            System.Drawing.Rectangle area = System.Windows.Forms.Screen.FromPoint(near.Location).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(near.Left - (int)(20 * scale), area.Right - width));
            int y = near.Bottom + gap;
            if (y + height > area.Bottom) y = near.Top - gap - height;
            if (y < area.Top) y = Math.Max(area.Top, area.Bottom - height);
            Native.SetWindowPos(handle, IntPtr.Zero, x - edge, y - edge, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }

        internal static string Read(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (StreamReader reader = new StreamReader(stream)) return reader.ReadToEnd();
        }

        internal static void Paint(Window window, Theme theme)
        {
            bool dark = theme.Back.GetBrightness() < 0.5f;
            Set(window, "Back", Convert(theme.Back));
            Set(window, "Base", (Color)ColorConverter.ConvertFromString(dark ? "#101118" : "#E6E7F0"));
            Set(window, "Field", (Color)ColorConverter.ConvertFromString(dark ? "#292B3A" : "#EEEFF5"));
            Set(window, "Card", (Color)ColorConverter.ConvertFromString(dark ? "#21222E" : "#F7F7FB"));
            Set(window, "Line", (Color)ColorConverter.ConvertFromString(dark ? "#3A3C4F" : "#D3D5E2"));
            Set(window, "Off", (Color)ColorConverter.ConvertFromString(dark ? "#62657A" : "#8B8EA3"));
            Set(window, "Hover", (Color)ColorConverter.ConvertFromString(dark ? "#14FFFFFF" : "#0F000000"));
            // Muted text scrolls over the strongest part of the wash and must stay readable there.
            double wash = dark ? 0.4 : 0.25;
            window.Resources["Wash"] = wash;
            Set(window, "Text", Convert(theme.Text));
            Set(window, "Muted", Convert(theme.Muted));
            Set(window, "Accent", Convert(theme.Accent));
            Color mark = Convert(theme.Accent);
            Set(window, "Mark", Color.FromArgb((byte)(dark ? 90 : 48), mark.R, mark.G, mark.B));
            Set(window, "OnAccent", Convert(theme.OnAccent));
            Color top = Convert(theme.Accent);
            // The colour of Windows can be anything, so it may have to be weaker still.
            while (top.A > 15 && Theme.Contrast(theme.Muted, Mix(theme.Accent, theme.Back, wash * top.A / 255)) < 4.5) top.A -= 15;
            window.Resources["AccentWash"] = new LinearGradientBrush(top, Color.FromArgb(0, top.R, top.G, top.B), 90);
            PaintEdges(window, theme);
        }

        /// <summary>What a contrast theme needs beyond its colours: edges around everything that can be used, and no shades.</summary>
        private static void PaintEdges(Window window, Theme theme)
        {
            bool strong = theme.HighContrast;
            Color back = Convert(theme.Back), text = Convert(theme.Text), accent = Convert(theme.Accent), onAccent = Convert(theme.OnAccent);
            window.Resources["EdgeWidth"] = new Thickness(strong ? 1 : 0);
            window.Resources["Thumb"] = strong ? 1.0 : 0.35;
            window.Resources["ThumbOver"] = strong ? 1.0 : 0.7;
            Set(window, "Knob", strong ? text : Colors.White);
            Set(window, "Badge", strong ? accent : Color.FromRgb(11, 122, 110));
            Set(window, "OnBadge", strong ? onAccent : Colors.White);
            Set(window, "Danger", strong ? accent : Color.FromRgb(216, 58, 66));
            Set(window, "OnDanger", strong ? onAccent : Colors.White);
            if (strong)
            {
                foreach (string shade in new string[] { "Base", "Card", "Field", "Off" }) Set(window, shade, back);
                Set(window, "Line", text);
                Set(window, "Hover", Convert(theme.Hover));
                window.Resources["Wash"] = 0.0;
            }
            window.Resources["Rim"] = window.Resources[strong ? "Text" : "Field"];
            window.Resources["Picked"] = window.Resources[strong ? "Accent" : "Field"];
            window.Resources["OnPicked"] = window.Resources[strong ? "OnAccent" : "Text"];
        }

        /// <summary>Shows a picture made with System.Drawing, transparency included.</summary>
        internal static BitmapSource Picture(System.Drawing.Bitmap image, float scale)
        {
            System.Drawing.Rectangle all = new System.Drawing.Rectangle(0, 0, image.Width, image.Height);
            System.Drawing.Imaging.BitmapData data = image.LockBits(all, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try { return BitmapSource.Create(image.Width, image.Height, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, data.Scan0, data.Stride * data.Height, data.Stride); }
            finally { image.UnlockBits(data); }
        }

        private static System.Drawing.Color Mix(System.Drawing.Color over, System.Drawing.Color under, double part)
        {
            return System.Drawing.Color.FromArgb((int)(over.R * part + under.R * (1 - part)), (int)(over.G * part + under.G * (1 - part)), (int)(over.B * part + under.B * (1 - part)));
        }

        private static Color Convert(System.Drawing.Color c) { return Color.FromArgb(c.A, c.R, c.G, c.B); }
        private static void Set(Window window, string name, Color color) { window.Resources[name] = new SolidColorBrush(color); }
    }
}

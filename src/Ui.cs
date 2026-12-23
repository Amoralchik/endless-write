using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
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
            Window window = (Window)XamlReader.Parse(Read(name).Replace("<!--STYLES-->", Read("Styles.xaml")));
            Paint(window, Theme.Current());
            return window;
        }

        private static string Read(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (StreamReader reader = new StreamReader(stream)) return reader.ReadToEnd();
        }

        internal static void Paint(Window window, Theme theme)
        {
            bool dark = theme.Back.GetBrightness() < 0.5f;
            Set(window, "Back", (Color)ColorConverter.ConvertFromString(dark ? "#1F2023" : "#FFFFFF"));
            Set(window, "Side", (Color)ColorConverter.ConvertFromString(dark ? "#292A2E" : "#F3F4F6"));
            Set(window, "Field", (Color)ColorConverter.ConvertFromString(dark ? "#303136" : "#F7F8F9"));
            Set(window, "Line", (Color)ColorConverter.ConvertFromString(dark ? "#45474D" : "#D3D6DB"));
            Set(window, "Hover", (Color)ColorConverter.ConvertFromString(dark ? "#1AFFFFFF" : "#12000000"));
            Set(window, "Text", Convert(theme.Text));
            Set(window, "Muted", Convert(theme.Muted));
            Set(window, "Accent", Convert(theme.Accent));
            Set(window, "OnAccent", Convert(theme.OnAccent));
        }

        private static Color Convert(System.Drawing.Color c) { return Color.FromArgb(c.A, c.R, c.G, c.B); }
        private static void Set(Window window, string name, Color color) { window.Resources[name] = new SolidColorBrush(color); }
    }
}

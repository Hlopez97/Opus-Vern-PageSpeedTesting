using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using Microsoft.Win32;

namespace PageSpeedTester
{
    /// <summary>The light or dark look. It follows Windows until the user chooses one.</summary>
    static class Theme
    {
        static readonly string SettingFile = Path.Combine(ChromeHost.DataFolder, "theme.txt");

        public static bool IsDark { get; private set; }

        /// <summary>Loads the styles. Call once, before the window is created.</summary>
        public static void Load()
        {
            var parts = Application.Current.Resources.MergedDictionaries;
            IsDark = ReadChoice();
            parts.Add(ReadDictionary(IsDark ? "Theme.Dark.xaml" : "Theme.Light.xaml"));
            parts.Add(ReadDictionary("Styles.xaml"));
        }

        /// <summary>Changes the look and remembers it.</summary>
        public static void Choose(bool dark, Window window)
        {
            IsDark = dark;
            Application.Current.Resources.MergedDictionaries[0] = ReadDictionary(dark ? "Theme.Dark.xaml" : "Theme.Light.xaml");
            PaintTitleBar(window);
            Directory.CreateDirectory(ChromeHost.DataFolder);
            File.WriteAllText(SettingFile, dark ? "dark" : "light");
        }

        static bool ReadChoice()
        {
            try { return File.ReadAllText(SettingFile).Trim() == "dark"; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            object light = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            return light is int && (int)light == 0;
        }

        static ResourceDictionary ReadDictionary(string name)
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return (ResourceDictionary)XamlReader.Load(xaml);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        public static void PaintTitleBar(Window window)
        {
            const int UseImmersiveDarkMode = 20;
            int dark = IsDark ? 1 : 0;
            // Older versions of Windows 10 return an error and keep the normal title bar.
            DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, UseImmersiveDarkMode, ref dark, sizeof(int));
        }
    }
}

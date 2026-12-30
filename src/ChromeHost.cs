using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace PageSpeedTester
{
    /// <summary>
    /// Opens the Chrome installed on this computer with a profile that belongs to this app.
    /// Chrome does not allow programs to control its everyday profile, so sign-ins are made
    /// once in this one, and Chrome remembers them.
    /// </summary>
    static class ChromeHost
    {
        public static readonly string DataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PageSpeed Tester");
        static readonly string ProfileFolder = Path.Combine(DataFolder, "Chrome profile");
        static readonly string PortFile = Path.Combine(ProfileFolder, "DevToolsActivePort");

        public static string FindChrome()
        {
            const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe";
            foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using (RegistryKey k = root.OpenSubKey(key))
                {
                    string path = k == null ? null : k.GetValue(null) as string;
                    if (path != null && File.Exists(path.Trim('"'))) return path.Trim('"');
                }
            }
            foreach (string variable in new[] { "ProgramFiles", "ProgramFiles(x86)", "LocalAppData" })
            {
                string folder = Environment.GetEnvironmentVariable(variable);
                if (string.IsNullOrEmpty(folder)) continue;
                string path = Path.Combine(folder, @"Google\Chrome\Application\chrome.exe");
                if (File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary>The control port of the app's Chrome window, or 0 if it is not open.</summary>
        public static async Task<int> GetOpenPortAsync()
        {
            int port;
            try
            {
                // Chrome keeps this file open, so it has to be shared.
                using (var stream = new FileStream(PortFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                {
                    if (!int.TryParse(reader.ReadLine(), out port)) return 0;
                }
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }

            try
            {
                var request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/json/version");
                request.Proxy = null;
                Task<WebResponse> response = request.GetResponseAsync();
                if (await Task.WhenAny(response, Task.Delay(2000)) != response)
                {
                    request.Abort();
                    Task ignored = response.ContinueWith(t => t.Exception);
                    return 0;
                }
                using (await response) return port;
            }
            catch (WebException) { return 0; }
        }

        /// <summary>Opens the window, or adds the links as tabs if it is already open. Returns its control port.</summary>
        public static async Task<int> OpenAsync(params string[] urls)
        {
            int port = await GetOpenPortAsync();
            if (port != 0 && urls.Length == 0) return port;

            string chrome = FindChrome();
            if (chrome == null)
                throw new InvalidOperationException("Google Chrome was not found on this computer. Install it and try again.");

            Directory.CreateDirectory(ProfileFolder);
            if (port == 0)
            {
                try { File.Delete(PortFile); } catch (IOException) { }
            }

            string arguments = "\"--user-data-dir=" + ProfileFolder + "\""
                + " --remote-debugging-port=0 --remote-debugging-address=127.0.0.1"
                + " --no-first-run --no-default-browser-check"
                // Without these, Chrome slows down a window that is covered and the scores drop.
                + " --disable-background-timer-throttling --disable-renderer-backgrounding"
                + " --disable-backgrounding-occluded-windows";
            foreach (string url in urls) arguments += " \"" + new Uri(url).AbsoluteUri.Replace("\"", "%22") + "\"";
            Process.Start(new ProcessStartInfo(chrome, arguments) { UseShellExecute = false });

            for (int i = 0; port == 0 && i < 60; i++)
            {
                await Task.Delay(500);
                port = await GetOpenPortAsync();
            }
            if (port == 0)
                throw new InvalidOperationException(
                    "Chrome opened, but it did not allow the app to connect. Close that Chrome window and try again. "
                    + "On a company computer, a policy may be blocking remote debugging.");
            return port;
        }
    }
}

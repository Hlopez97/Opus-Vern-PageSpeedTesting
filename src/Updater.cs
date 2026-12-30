using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;

namespace PageSpeedTester
{
    /// <summary>
    /// Updates the app from the releases on GitHub. The new version is extracted to a work folder inside the
    /// app's folder. It then runs from there, waits for this one to close, takes its place and opens again.
    /// </summary>
    static class Updater
    {
        public class Release
        {
            public Version Version;
            public string Url, Sha256;
        }

        const string LatestRelease = "https://api.github.com/repos/Hlopez97/Opus-Vern-PageSpeedTesting/releases/latest";
        const string ZipName = "PageSpeed-Tester.zip";
        const string ExeName = "PageSpeed Tester.exe";
        const string WorkName = ".pagespeed-update";
        static readonly string AppFolder = AppDomain.CurrentDomain.BaseDirectory;

        public static Version Current
        {
            get { return ThreeParts(Assembly.GetExecutingAssembly().GetName().Version); }
        }

        static Version ThreeParts(Version v) { return new Version(v.Major, v.Minor, Math.Max(v.Build, 0)); }

        // ---- In the running app ----

        /// <summary>Returns the latest release, or null if this version is not older.</summary>
        public static async Task<Release> CheckAsync()
        {
            string text;
            using (WebResponse response = await OpenAsync(LatestRelease))
            using (var reader = new StreamReader(response.GetResponseStream()))
                text = await reader.ReadToEndAsync();

            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
            Version version;
            if (!Version.TryParse(Convert.ToString(data["tag_name"]).TrimStart('v'), out version))
                throw new InvalidOperationException("The latest version on GitHub has an unknown number.");
            version = ThreeParts(version);
            if (version <= Current) return null;

            var file = ((IEnumerable)data["assets"]).Cast<Dictionary<string, object>>().FirstOrDefault(a => (string)a["name"] == ZipName);
            object digest = null;
            if (file != null) file.TryGetValue("digest", out digest);
            string hash = digest as string;
            if (hash == null || !hash.StartsWith("sha256:"))
                throw new InvalidOperationException("Version " + version + " is on GitHub, but its download is not ready. Try again later.");
            return new Release { Version = version, Url = (string)file["browser_download_url"], Sha256 = hash.Substring(7) };
        }

        /// <summary>Downloads and checks the release, and extracts it next to the app.</summary>
        public static async Task DownloadAsync(Release release, Action<int> progress)
        {
            string work = Path.Combine(AppFolder, WorkName), zip = Path.Combine(work, ZipName), extracted = Path.Combine(work, "new");
            try
            {
                await Task.Run(() => RemoveWorkFolder());
                Directory.CreateDirectory(extracted);
            }
            catch (UnauthorizedAccessException)
            {
                throw new InvalidOperationException("Windows does not let the app change its own folder:\n\n" + AppFolder
                    + "\n\nMove the app to a folder of yours, such as Documents, and update again.");
            }

            using (WebResponse response = await OpenAsync(release.Url))
            using (Stream source = response.GetResponseStream())
            using (FileStream target = File.Create(zip))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await ReadAsync(source, buffer)) > 0)
                {
                    await target.WriteAsync(buffer, 0, read);
                    if (response.ContentLength > 0) progress((int)(target.Length * 100 / response.ContentLength));
                }
            }

            await Task.Run(() =>
            {
                using (SHA256 sha = SHA256.Create())
                using (FileStream stream = File.OpenRead(zip))
                    if (!BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("The download is damaged. Try again.");

                // Windows' own tar, because .NET cannot write the long paths of the engine.
                Run(Path.Combine(Environment.SystemDirectory, "tar.exe"), "-xf " + ZipName + " -C new", work);
                string exe = Path.Combine(extracted, "PageSpeed Tester", ExeName);
                if (!File.Exists(exe) || ThreeParts(new Version(FileVersionInfo.GetVersionInfo(exe).FileVersion)) != release.Version)
                    throw new InvalidOperationException("The download does not contain version " + release.Version + ".");
            });
        }

        /// <summary>Starts the downloaded version, which waits for this one to close. Close the app right after.</summary>
        public static void StartInstall()
        {
            string exe = Path.Combine(AppFolder, WorkName, "new", "PageSpeed Tester", ExeName);
            Process.Start(new ProcessStartInfo(exe, "--install " + Process.GetCurrentProcess().Id) { UseShellExecute = false, WorkingDirectory = AppFolder });
        }

        /// <summary>Removes what an update left behind. The installer may still be closing, so it tries for a while.</summary>
        public static void CleanUp()
        {
            Task.Run(() =>
            {
                for (int i = 0; i < 15; i++)
                {
                    try { RemoveWorkFolder(); return; }
                    catch (Exception) { Thread.Sleep(1000); }
                }
            });
        }

        static void RemoveWorkFolder()
        {
            string work = Path.Combine(AppFolder, WorkName);
            if (!Directory.Exists(work)) return;
            Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c rd /s /q " + WorkName, AppFolder);
            if (Directory.Exists(work)) throw new IOException("The files of an earlier update are still in use. Restart the computer and try again.");
        }

        static async Task<WebResponse> OpenAsync(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "PageSpeed-Tester";
            try { return await WithTimeout(request.GetResponseAsync(), request.Abort); }
            catch (WebException ex)
            {
                if (ex.Response != null) throw new InvalidOperationException("GitHub did not provide the update. Try again later.\n\n" + ex.Message);
                throw new InvalidOperationException("GitHub could not be reached. Check the internet connection and try again.\n\n" + ex.Message);
            }
        }

        static async Task<int> ReadAsync(Stream source, byte[] buffer)
        {
            try { return await WithTimeout(source.ReadAsync(buffer, 0, buffer.Length), source.Close); }
            catch (Exception ex)
            {
                if (!(ex is WebException || ex is IOException || ex is ObjectDisposedException)) throw;
                throw new InvalidOperationException("The download was interrupted. Try again.\n\n" + ex.Message);
            }
        }

        static async Task<T> WithTimeout<T>(Task<T> task, Action cancel)
        {
            if (await Task.WhenAny(task, Task.Delay(30000)) == task) return await task;
            Task ignored = task.ContinueWith(t => t.Exception);
            cancel();
            throw new WebException("There was no answer for 30 seconds.");
        }

        static void Run(string program, string arguments, string folder)
        {
            var info = new ProcessStartInfo(program, arguments)
                { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            using (Process p = Process.Start(info))
            {
                string errors = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new IOException("The update files could not be prepared. " + errors.Trim());
            }
        }

        // ---- In the downloaded version, started with --install ----

        /// <summary>Puts this version in place of the old one. Only the app's own files are touched.</summary>
        public static void Install(int oldProcess)
        {
            // This runs from <app>\.pagespeed-update\new\PageSpeed Tester
            string source = AppFolder.TrimEnd('\\');
            string work = Path.GetDirectoryName(Path.GetDirectoryName(source));
            string app = Path.GetDirectoryName(work), old = Path.Combine(work, "old");
            if (Path.GetFileName(work) != WorkName) return;

            try
            {
                using (Process p = Process.GetProcessById(oldProcess))
                    if (!p.WaitForExit(120000)) { Warn("The app did not close, so it was not updated."); return; }
            }
            catch (ArgumentException) { /* It has closed already. */ }

            var done = new List<string>();
            bool updated = false;
            try
            {
                Directory.CreateDirectory(old);
                foreach (string item in Directory.GetFileSystemEntries(source))
                {
                    string name = Path.GetFileName(item), place = Path.Combine(app, name);
                    if (Exists(place)) Retry(() => Directory.Move(place, Path.Combine(old, name)));
                    done.Add(name);
                    // This program is in use, so files are copied. The engine folder is not, and moving it is instant.
                    if (Directory.Exists(item)) Retry(() => Directory.Move(item, place)); else File.Copy(item, place);
                }
                updated = true;
            }
            catch (Exception ex)
            {
                foreach (string name in done)
                {
                    string place = Path.Combine(app, name), saved = Path.Combine(old, name);
                    try
                    {
                        if (Directory.Exists(place)) Directory.Move(place, Path.Combine(source, name)); else File.Delete(place);
                        if (Exists(saved)) Directory.Move(saved, place);
                    }
                    catch (Exception) { /* Keep putting back the others. */ }
                }
                Warn("The update could not be installed, so the earlier version was kept.\n\n" + ex.Message);
            }
            Process.Start(new ProcessStartInfo(Path.Combine(app, ExeName), updated ? "--updated" : "") { UseShellExecute = false, WorkingDirectory = app });
        }

        static bool Exists(string path) { return File.Exists(path) || Directory.Exists(path); }

        /// <summary>A virus scanner can hold a file for a moment.</summary>
        static void Retry(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                catch (Exception ex)
                {
                    if (i >= 20 || !(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    Thread.Sleep(500);
                }
            }
        }

        static void Warn(string text)
        {
            MessageBox.Show(text, "PageSpeed Tester", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

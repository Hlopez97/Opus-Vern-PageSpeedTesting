using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("PageSpeed Tester")]
[assembly: AssemblyProduct("PageSpeed Tester")]
[assembly: AssemblyVersion("1.0.2.0")]

namespace PageSpeedTester
{
    public class Row : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public string Url { get; set; }
        public string Device { get; set; }
        public string Performance { get; set; }
        public string Accessibility { get; set; }
        public string BestPractices { get; set; }
        public string Seo { get; set; }
        public string Lcp { get; set; }
        public string Tbt { get; set; }
        public string Cls { get; set; }
        public string Status { get; set; }
        public string Report { get; set; }
        public bool Finished { get; set; }

        public string PerformanceLevel { get { return Level(Performance); } }
        public string AccessibilityLevel { get { return Level(Accessibility); } }
        public string BestPracticesLevel { get { return Level(BestPractices); } }
        public string SeoLevel { get { return Level(Seo); } }

        static string Level(string score)
        {
            int value;
            if (!int.TryParse(score, out value)) return "";
            return value >= 90 ? "good" : value >= 50 ? "ok" : "bad";
        }

        /// <summary>Tells the table that any of the values may have changed.</summary>
        public void Refresh()
        {
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null));
        }
    }

    class MainWindow
    {
        static readonly string EngineFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine");
        static readonly string SettingsFile = Path.Combine(ChromeHost.DataFolder, "last-folder.txt");

        public readonly Window Window;
        readonly TextBox urlsBox, nameBox, folderBox, logBox;
        readonly CheckBox desktopBox, mobileBox;
        readonly ComboBox runsBox;
        readonly Button loadButton, browseButton, signInButton, startButton, stopButton, openButton;
        readonly Button addButton, summaryButton, backButton, removeAllButton, externalButton;
        readonly Button updateButton;
        readonly TextBlock updateText;
        readonly CheckBox darkBox;
        readonly SummaryList summaries = new SummaryList();
        readonly TabControl tabs;
        readonly TabItem reportTab;
        readonly ReportViewer viewer;
        readonly DataGrid grid;
        readonly TextBlock statusText;
        readonly ProgressBar progress;

        readonly ObservableCollection<Row> rows = new ObservableCollection<Row>();
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        Process engine;
        string outFolder, fatalError;
        bool stopRequested, closing;
        Updater.Release update;

        public MainWindow(bool updated)
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                Window = (Window)XamlReader.Load(xaml);

            urlsBox = Find<TextBox>("UrlsBox"); nameBox = Find<TextBox>("NameBox"); folderBox = Find<TextBox>("FolderBox");
            desktopBox = Find<CheckBox>("DesktopBox"); mobileBox = Find<CheckBox>("MobileBox"); runsBox = Find<ComboBox>("RunsBox");
            loadButton = Find<Button>("LoadButton"); browseButton = Find<Button>("BrowseButton");
            signInButton = Find<Button>("SignInButton"); startButton = Find<Button>("StartButton");
            stopButton = Find<Button>("StopButton"); openButton = Find<Button>("OpenButton");
            grid = Find<DataGrid>("ResultsGrid"); statusText = Find<TextBlock>("StatusText"); progress = Find<ProgressBar>("Progress");

            logBox = Find<TextBox>("LogBox"); tabs = Find<TabControl>("Tabs"); reportTab = Find<TabItem>("ReportTab");
            summaryButton = Find<Button>("SummaryButton"); backButton = Find<Button>("BackButton");
            addButton = Find<Button>("AddButton"); removeAllButton = Find<Button>("RemoveAllButton");
            externalButton = Find<Button>("ExternalButton"); darkBox = Find<CheckBox>("DarkBox");
            Find<TextBlock>("VersionText").Text = "PageSpeed Tester " + Updater.Current;
            updateButton = Find<Button>("UpdateButton"); updateText = Find<TextBlock>("UpdateText");
            viewer = new ReportViewer(Find<Border>("ReportHost"));
            viewer.Changed += UpdateReportButtons;
            viewer.ListAction += async action => await Guard(() => HandleListActionAsync(action));

            darkBox.IsChecked = Theme.IsDark;
            // Not Click, which screen readers do not raise.
            darkBox.Checked += delegate { ChangeTheme(); };
            darkBox.Unchecked += delegate { ChangeTheme(); };
            Window.SourceInitialized += delegate { Theme.PaintTitleBar(Window); };

            grid.ItemsSource = rows;
            folderBox.Text = LoadLastFolder();
            loadButton.Click += delegate { LoadFile(); };
            browseButton.Click += delegate { Browse(); };
            signInButton.Click += async delegate { await Guard(SignInAsync); };
            startButton.Click += async delegate { await Guard(StartAsync); };
            stopButton.Click += delegate { Stop(); };
            openButton.Click += async delegate { await Guard(ShowSummariesAsync); };
            grid.MouseDoubleClick += async delegate { await Guard(OpenSelectedReportAsync); };
            summaryButton.Click += async delegate { await Guard(ShowSummariesAsync); };
            backButton.Click += delegate { viewer.GoBack(); };
            addButton.Click += async delegate { await Guard(AddSummariesAsync); };
            removeAllButton.Click += async delegate { await Guard(() => { summaries.Clear(); return ShowSummariesAsync(); }); };
            externalButton.Click += delegate { OpenPath(viewer.CurrentFile ?? SummaryList.PageFile); };
            updateButton.Click += async delegate { await Guard(UpdateAsync); };
            Window.Closing += OnClosing;
            if (updated)
            {
                updateText.Text = "The update is installed.";
                statusText.Text = "Updated to version " + Updater.Current + ".";
            }
        }

        T Find<T>(string name) where T : class { return (T)Window.FindName(name); }

        void Warn(string text)
        {
            MessageBox.Show(Window, text, "PageSpeed Tester", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        async Task Guard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                if (engine == null) SetRunning(false);
                statusText.Text = "Something went wrong.";
                Log("Error: " + ex.Message);
                Warn(ex.Message);
            }
        }

        void ChangeTheme()
        {
            try { Theme.Choose(darkBox.IsChecked == true, Window); }
            catch (Exception ex) { Warn("The theme could not be saved: " + ex.Message); }
            viewer.ApplyTheme();
        }

        /// <summary>The first click looks for a newer version, and the second one installs it.</summary>
        async Task UpdateAsync()
        {
            updateButton.IsEnabled = false;
            string failed = "The update did not finish.";
            try
            {
                if (update == null)
                {
                    failed = "Could not check for updates.";
                    updateText.Text = "Checking…";
                    update = await Updater.CheckAsync();
                    if (update == null) { updateText.Text = "You have the latest version."; return; }
                    updateText.Text = "Version " + update.Version + " is available. The app closes and opens again by itself.";
                    updateButton.Content = "_Update and restart";
                    return;
                }
                // A test cannot start while the app is about to close.
                startButton.IsEnabled = signInButton.IsEnabled = false;
                string text = "Downloading version " + update.Version + "… ";
                updateText.Text = text;
                await Updater.DownloadAsync(update, percent => updateText.Text = percent < 100 ? text + percent + "%" : "Preparing the update…");
                if (closing) return;
                updateText.Text = "Restarting…";
                Updater.StartInstall();
                Window.Close();
            }
            catch (Exception)
            {
                updateText.Text = failed;
                startButton.IsEnabled = signInButton.IsEnabled = true;
                throw;
            }
            finally { if (!closing) updateButton.IsEnabled = true; }
        }

        void Log(string text)
        {
            logBox.AppendText(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + text + Environment.NewLine);
            logBox.ScrollToEnd();
        }

        // ---- Input ----

        static string LoadLastFolder()
        {
            try
            {
                string folder = File.ReadAllText(SettingsFile).Trim();
                if (Directory.Exists(folder)) return folder;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PageSpeed results");
        }

        void LoadFile()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Lists of links (*.txt;*.csv)|*.txt;*.csv|All files|*.*" };
            if (dialog.ShowDialog(Window) != true) return;
            string text;
            try { text = File.ReadAllText(dialog.FileName); }
            catch (Exception ex) { Warn("The file could not be read: " + ex.Message); return; }

            // A .csv can hold other columns, so only take what is clearly a link. A .txt is taken as it is.
            if (!dialog.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                text = string.Join(Environment.NewLine, Regex.Matches(text, @"https?://[^\s,;""<>]+").Cast<Match>().Select(m => m.Value));
            if (text.Trim().Length == 0) { Warn("No links were found in that file."); return; }
            string current = urlsBox.Text.TrimEnd();
            urlsBox.Text = (current.Length > 0 ? current + Environment.NewLine : "") + text.Trim();
        }

        void Browse()
        {
            using (var dialog = new Forms.FolderBrowserDialog { Description = "Where should the results folder be created?" })
            {
                if (Directory.Exists(folderBox.Text)) dialog.SelectedPath = folderBox.Text;
                if (dialog.ShowDialog() == Forms.DialogResult.OK) folderBox.Text = dialog.SelectedPath;
            }
        }

        /// <summary>Reads the links, adding https:// where it is missing. Throws if one is not a link.</summary>
        List<string> ReadUrls()
        {
            var urls = new List<string>();
            var bad = new List<string>();
            foreach (string item in urlsBox.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                string text = item;
                if (text.IndexOf("://", StringComparison.Ordinal) < 0)
                    text = (Regex.IsMatch(text, @"^(localhost|127\.0\.0\.1)([:/]|$)", RegexOptions.IgnoreCase) ? "http://" : "https://") + text;
                Uri uri;
                bool ok = Uri.TryCreate(text, UriKind.Absolute, out uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    && (uri.Host.Contains(".") || uri.Host == "localhost");
                if (!ok) bad.Add(item);
                else if (!urls.Contains(uri.AbsoluteUri)) urls.Add(uri.AbsoluteUri);
            }
            if (bad.Count > 0)
                throw new InvalidOperationException("These are not valid links:\n\n" + string.Join("\n", bad.Take(10)));
            return urls;
        }

        static string CleanName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
            name = name.Trim().TrimEnd('.', ' ');
            // The name is also in the report names, so a long one could pass the path limit of Windows.
            if (name.Length > 50) name = name.Substring(0, 50).TrimEnd('.', ' ');
            return Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase) ? "_" + name : name;
        }

        // ---- Actions ----

        async Task SignInAsync()
        {
            // One tab per site is enough to sign in.
            string[] sites = ReadUrls().GroupBy(u => new Uri(u).Host).Select(g => g.First()).Take(15).ToArray();
            signInButton.IsEnabled = false;
            statusText.Text = "Opening Chrome…";
            Log("Opening Chrome to sign in");
            try { await ChromeHost.OpenAsync(sites); }
            finally { signInButton.IsEnabled = true; }
            statusText.Text = "Sign in to the locked sites in the Chrome window that opened, leave it open, then click Start test.";
        }

        async Task StartAsync()
        {
            List<string> urls = ReadUrls();
            string name = CleanName(nameBox.Text);
            string parent = Environment.ExpandEnvironmentVariables(folderBox.Text.Trim().Trim('"'));
            var devices = new List<string>();
            if (desktopBox.IsChecked == true) devices.Add("desktop");
            if (mobileBox.IsChecked == true) devices.Add("mobile");

            if (urls.Count == 0) { Warn("Add at least one link to test."); urlsBox.Focus(); return; }
            if (name.Length == 0) { Warn("Enter a name for this test."); nameBox.Focus(); return; }
            if (parent.Length == 0 || !Path.IsPathRooted(parent)) { Warn("Choose the folder to save in."); folderBox.Focus(); return; }
            if (devices.Count == 0) { Warn("Choose Desktop, Mobile or both."); return; }
            string node = Path.Combine(EngineFolder, "node.exe");
            if (!File.Exists(node))
                throw new InvalidOperationException("The \"engine\" folder is missing. Extract the whole zip file and run the app from there.");

            SetRunning(true);
            stopRequested = false;
            fatalError = null;
            statusText.Text = "Opening Chrome…";
            logBox.Clear();
            Log("Opening Chrome");
            int port = await ChromeHost.OpenAsync();
            if (stopRequested || closing) { SetRunning(false); statusText.Text = "Stopped."; return; }

            // Never write over the results of an earlier test.
            outFolder = Path.Combine(parent, name);
            if (Directory.Exists(outFolder) || File.Exists(outFolder))
                outFolder = Path.Combine(parent, name + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(outFolder);
            Directory.CreateDirectory(ChromeHost.DataFolder);
            File.WriteAllText(SettingsFile, parent);

            rows.Clear();
            foreach (string url in urls)
                foreach (string device in devices)
                    rows.Add(new Row { Url = url, Device = device, Status = "Waiting" });
            progress.Maximum = rows.Count;
            progress.Value = 0;
            openButton.IsEnabled = false;
            Log("Saving results in " + outFolder);
            Log("Testing " + urls.Count + (urls.Count == 1 ? " page on " : " pages on ") + string.Join(" and ", devices));
            statusText.Text = "Testing. Leave the Chrome window open, and avoid heavy work on this computer until it finishes.";

            var job = new Dictionary<string, object>
            {
                { "port", port }, { "outDir", outFolder }, { "name", nameBox.Text.Trim() }, { "urls", urls },
                { "devices", devices }, { "runs", int.Parse((string)((ComboBoxItem)runsBox.SelectedItem).Tag) }
            };
            string jobFile = Path.Combine(Path.GetTempPath(), "pagespeed-tester-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(jobFile, json.Serialize(job), new UTF8Encoding(false));
            try { await RunEngineAsync(node, jobFile, devices.Count); }
            finally { File.Delete(jobFile); }
            await ShowOutcomeAsync();
        }

        async Task RunEngineAsync(string node, string jobFile, int devicesPerPage)
        {
            var info = new ProcessStartInfo(node, "runner.mjs \"" + jobFile + "\"")
            {
                WorkingDirectory = EngineFolder, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            using (engine = Process.Start(info))
            {
                try
                {
                    Task<string> errors = engine.StandardError.ReadToEndAsync();
                    string line;
                    while ((line = await engine.StandardOutput.ReadLineAsync()) != null)
                        if (line.StartsWith("@@")) Handle(json.Deserialize<Dictionary<string, object>>(line.Substring(2)), devicesPerPage);
                    string errorText = await errors;
                    engine.WaitForExit();
                    if (engine.ExitCode != 0 && fatalError == null && !stopRequested)
                        fatalError = errorText.Trim().Length > 0 ? errorText.Trim() : "The test engine stopped unexpectedly.";
                }
                finally { engine = null; }
            }
        }

        static string Text(Dictionary<string, object> message, string key)
        {
            object value;
            return message.TryGetValue(key, out value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : "";
        }

        static string Metric(Dictionary<string, object> message, string key, double divisor, string format)
        {
            object value;
            if (!message.TryGetValue(key, out value) || value == null) return "";
            return (Convert.ToDouble(value, CultureInfo.InvariantCulture) / divisor).ToString(format, CultureInfo.InvariantCulture);
        }

        void Handle(Dictionary<string, object> message, int devicesPerPage)
        {
            string type = Text(message, "type");
            if (type == "log") { Log(Text(message, "text")); return; }
            if (type == "fatal") { fatalError = Text(message, "text"); return; }
            if (type != "status" && type != "result") return;

            string device = Text(message, "device");
            Row row = rows.Skip(Convert.ToInt32(message["index"]) * devicesPerPage).Take(devicesPerPage).First(r => r.Device == device);
            if (type == "status")
            {
                row.Status = Text(message, "text");
            }
            else
            {
                string status = Text(message, "status"), note = Text(message, "note");
                row.Finished = true;
                row.Performance = Text(message, "performance");
                row.Accessibility = Text(message, "accessibility");
                row.BestPractices = Text(message, "bestPractices");
                row.Seo = Text(message, "seo");
                row.Lcp = Metric(message, "lcp", 1000, "0.0' s'");
                row.Tbt = Metric(message, "tbt", 1, "0' ms'");
                row.Cls = Metric(message, "cls", 1, "0.000");
                row.Report = Text(message, "report");
                row.Status = status == "done" ? (note.Length > 0 ? "Done. " + note : "Done")
                    : (status == "locked" ? "Needs sign-in: " : "Failed: ") + note;
                progress.Value++;
            }
            row.Refresh();
            grid.ScrollIntoView(row);
        }

        async Task ShowOutcomeAsync()
        {
            foreach (Row row in rows.Where(r => !r.Finished)) { row.Status = "Not tested"; row.Refresh(); }
            int done = rows.Count(r => r.Status.StartsWith("Done"));
            int locked = rows.Count(r => r.Status.StartsWith("Needs sign-in"));
            int failed = rows.Count(r => r.Status.StartsWith("Failed"));
            SetRunning(false);
            string summary = Path.Combine(outFolder, "summary.html");
            bool hasSummary = File.Exists(summary);
            openButton.IsEnabled = hasSummary;

            bool incomplete = rows.Any(r => !r.Finished);
            string text = (stopRequested ? "Stopped. " : incomplete ? "Ended early. " : "Finished. ") + done + " of " + rows.Count + " tests done";
            if (failed > 0) text += ", " + failed + " failed";
            if (locked > 0) text += ", " + locked + " need a sign-in. Open Chrome, sign in, and start again";
            statusText.Text = text + ". Saved in " + outFolder;
            if (fatalError != null) Log("Error: " + fatalError);
            Log(text);
            File.WriteAllText(Path.Combine(outFolder, "log.txt"), logBox.Text, Encoding.UTF8);
            if (closing) return;
            if (hasSummary && rows.Any(r => r.Finished))
            {
                summaries.Add(summary, true);
                await ShowSummariesAsync();
            }
            if (fatalError != null) Warn("The test could not finish:\n\n" + fatalError);
            else if (incomplete && !stopRequested) Warn("The Chrome window was closed before all the tests finished.");
        }

        void SetRunning(bool running)
        {
            foreach (Control c in new Control[] { urlsBox, nameBox, folderBox, desktopBox, mobileBox, runsBox, loadButton, browseButton, signInButton, startButton, updateButton })
                c.IsEnabled = !running;
            stopButton.IsEnabled = running;
        }

        async void Stop()
        {
            stopRequested = true;
            stopButton.IsEnabled = false;
            statusText.Text = "Stopping…";
            Log("Stopping");
            Process current = engine;
            if (current == null) return;
            try
            {
                current.StandardInput.WriteLine("stop");
                await Task.Delay(10000);
                if (engine == current) current.Kill();
            }
            catch (InvalidOperationException) { }
            catch (IOException) { }
            catch (Win32Exception) { }
        }

        // ---- Reports ----

        async Task ShowReportAsync(string file)
        {
            // The viewer can only load while its tab is showing.
            tabs.SelectedItem = reportTab;
            if (!await viewer.ShowAsync(file)) Log("Opened the report in the default browser");
            UpdateReportButtons();
        }

        void UpdateReportButtons()
        {
            summaryButton.IsEnabled = removeAllButton.IsEnabled = summaries.Count > 0;
            backButton.IsEnabled = viewer.CanGoBack;
            externalButton.IsEnabled = summaries.Count > 0;
        }

        async Task OpenSelectedReportAsync()
        {
            var row = grid.SelectedItem as Row;
            if (row != null && !string.IsNullOrEmpty(row.Report))
                await ShowReportAsync(Path.Combine(outFolder, row.Report.Replace('/', '\\')));
        }

        async Task ShowSummariesAsync()
        {
            summaries.WritePage();
            await ShowReportAsync(SummaryList.PageFile);
        }

        async Task AddSummariesAsync()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose the summary.html of an earlier test", Filter = "Summaries (summary*.html)|summary*.html|All reports (*.html)|*.html", Multiselect = true
            };
            if (Directory.Exists(folderBox.Text)) dialog.InitialDirectory = folderBox.Text;
            if (dialog.ShowDialog(Window) != true) return;
            string[] wrong = dialog.FileNames.Where(f => !summaries.Add(f, false)).ToArray();
            if (wrong.Length < dialog.FileNames.Length) await ShowSummariesAsync();
            if (wrong.Length > 0)
                Warn("This is not a summary. Choose the summary.html in the folder of a test:\n\n" + string.Join("\n", wrong));
        }

        async Task HandleListActionAsync(string action)
        {
            string[] parts = (action ?? "").Split(':');
            int id;
            if (parts.Length != 2 || !int.TryParse(parts[1], out id)) return;
            if (parts[0] == "remove")
            {
                summaries.Remove(id);
                await ShowSummariesAsync();
            }
            else if (parts[0] == "folder" && summaries.FolderOf(id) != null) OpenPath(summaries.FolderOf(id));
        }

        void OpenPath(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Warn("Could not open " + path + "\n\n" + ex.Message); }
        }

        async void OnClosing(object sender, CancelEventArgs e)
        {
            if (closing) return;
            if (engine != null && MessageBox.Show(Window, "A test is running. Stop it and close?", "PageSpeed Tester",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { e.Cancel = true; return; }

            // Hold the close until Chrome has shut down cleanly, so it saves the sign-ins.
            e.Cancel = true;
            closing = true;
            Window.IsEnabled = false;
            try
            {
                if (engine != null)
                {
                    Stop();
                    for (int i = 0; engine != null && i < 60; i++) await Task.Delay(200);
                }
                int port = await ChromeHost.GetOpenPortAsync();
                if (port != 0)
                {
                    statusText.Text = "Closing Chrome…";
                    var info = new ProcessStartInfo(Path.Combine(EngineFolder, "node.exe"), "runner.mjs --close " + port)
                        { WorkingDirectory = EngineFolder, UseShellExecute = false, CreateNoWindow = true };
                    using (Process p = Process.Start(info)) await Task.Run(() => p.WaitForExit(10000));
                }
            }
            catch (Exception) { /* Closing the app matters more than closing Chrome. */ }
            Application.Current.Shutdown();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            int oldProcess;
            if (args.Length == 2 && args[0] == "--install" && int.TryParse(args[1], out oldProcess))
            {
                Updater.Install(oldProcess);
                return;
            }
            bool first;
            using (new System.Threading.Mutex(true, "PageSpeedTester.SingleInstance", out first))
            {
                if (!first)
                {
                    MessageBox.Show("PageSpeed Tester is already open.", "PageSpeed Tester");
                    return;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Theme.Load();
                Updater.CleanUp();
                app.Run(new MainWindow(args.Contains("--updated")).Window);
            }
        }
    }
}

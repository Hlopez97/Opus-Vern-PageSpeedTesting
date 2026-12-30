using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PageSpeedTester
{
    /// <summary>Shows report files inside the app, or in the default browser if WebView2 is missing.</summary>
    class ReportViewer
    {
        readonly Border host;
        WebView2 view;
        bool unavailable;

        /// <summary>Raised after a report was shown or the user moved to another one.</summary>
        public event Action Changed;

        /// <summary>Raised with "remove:<id>" or "folder:<id>" when a link in the list of summaries is clicked.</summary>
        public event Action<string> ListAction;

        public ReportViewer(Border host) { this.host = host; }

        public bool CanGoBack { get { return view != null && view.CanGoBack; } }
        public void GoBack() { if (CanGoBack) view.GoBack(); }

        /// <summary>The report on screen, or null.</summary>
        public string CurrentFile
        {
            get { return view != null && view.Source != null && view.Source.IsFile ? view.Source.LocalPath : null; }
        }

        /// <summary>Returns false if the report had to be opened in the default browser.</summary>
        public async Task<bool> ShowAsync(string file)
        {
            if (view == null && !unavailable) await CreateAsync();
            if (unavailable) { OpenOutside(file); return false; }
            var target = new Uri(file);
            if (target == view.Source) view.Reload(); else view.Source = target;
            return true;
        }

        /// <summary>Makes the reports follow the theme of the app.</summary>
        public void ApplyTheme()
        {
            if (view == null) return;
            view.DefaultBackgroundColor = Theme.IsDark ? System.Drawing.Color.FromArgb(15, 23, 40) : System.Drawing.Color.FromArgb(255, 243, 228);
            view.CoreWebView2.Profile.PreferredColorScheme =
                Theme.IsDark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            // A Lighthouse report picks its colors only while it loads.
            if (CurrentFile != null) view.CoreWebView2.Reload();
        }

        async Task CreateAsync()
        {
            var created = new WebView2();
            try
            {
                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(
                    null, Path.Combine(ChromeHost.DataFolder, "Report viewer"));
                host.Child = created;
                await created.EnsureCoreWebView2Async(environment);
            }
            catch (Exception)
            {
                unavailable = true;
                created.Dispose();
                host.Child = new TextBlock
                {
                    Text = "Reports open in your browser, because Microsoft Edge WebView2 is not available on this computer.",
                    Margin = new System.Windows.Thickness(20), TextWrapping = System.Windows.TextWrapping.Wrap
                };
                return;
            }
            // The viewer is for reports only: links to websites go to the default browser.
            created.CoreWebView2.NavigationStarting += (s, e) =>
            {
                if (!IsWeb(e.Uri)) return;
                e.Cancel = true;
                OpenOutside(e.Uri);
            };
            created.CoreWebView2.NewWindowRequested += (s, e) =>
            {
                // Lighthouse's treemap gets its data from the report, so it has to open from here.
                if (e.Uri.StartsWith("https://googlechrome.github.io/", StringComparison.OrdinalIgnoreCase)) return;
                e.Handled = true;
                if (IsWeb(e.Uri)) OpenOutside(e.Uri);
            };
            created.CoreWebView2.WebMessageReceived += (s, e) =>
            {
                // Only the list of summaries may ask for something, not a report.
                if (new Uri(e.Source) == new Uri(SummaryList.PageFile) && ListAction != null) ListAction(e.TryGetWebMessageAsString());
            };
            created.CoreWebView2.HistoryChanged += delegate { if (Changed != null) Changed(); };
            view = created;
            ApplyTheme();
        }

        static bool IsWeb(string uri)
        {
            return uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        }

        public static void OpenOutside(string target)
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
    }
}
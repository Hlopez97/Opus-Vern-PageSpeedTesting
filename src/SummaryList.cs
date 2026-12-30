using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace PageSpeedTester
{
    /// <summary>The summaries shown together in the Report tab. Removing one never deletes its files.</summary>
    class SummaryList
    {
        class Item
        {
            public int Id;
            public string File;
            public string Html;
        }

        public static readonly string PageFile = Path.Combine(ChromeHost.DataFolder, "Summaries.html");
        static readonly string EngineFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine");
        readonly List<Item> items = new List<Item>();
        int lastId;

        public int Count { get { return items.Count; } }

        /// <summary>Adds a summary.html. One that is already listed is read again. Returns false if it is another kind of file.</summary>
        public bool Add(string file, bool first)
        {
            string html = File.ReadAllText(file);
            if (!html.Contains("PageSpeed results</title>") || !html.Contains("<div class=\"wrap\">")) return false;
            int place = items.FindIndex(i => i.File.Equals(file, StringComparison.OrdinalIgnoreCase));
            if (place >= 0) items.RemoveAt(place);
            items.Insert(first ? 0 : place >= 0 ? place : items.Count, new Item { Id = ++lastId, File = file, Html = html });
            return true;
        }

        public void Remove(int id) { items.RemoveAll(i => i.Id == id); }
        public void Clear() { items.Clear(); }

        public string FolderOf(int id)
        {
            Item item = items.FirstOrDefault(i => i.Id == id);
            return item == null ? null : Path.GetDirectoryName(item.File);
        }

        /// <summary>Writes the page that shows the whole list.</summary>
        public void WritePage()
        {
            var data = items.Select(i => new Dictionary<string, object>
            {
                { "id", i.Id }, { "html", i.Html }, { "folder", new Uri(Path.GetDirectoryName(i.File) + "\\").AbsoluteUri }
            }).ToArray();
            // The serializer writes < as \u003c, so the data cannot end the script block early.
            string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(data);
            string page = Template
                .Replace("%NONCE%", Guid.NewGuid().ToString("N"))
                .Replace("%ICON%", Convert.ToBase64String(File.ReadAllBytes(Path.Combine(EngineFolder, "icon.svg"))))
                .Replace("%CSS%", File.ReadAllText(Path.Combine(EngineFolder, "report.css")))
                .Replace("%DATA%", json);
            Directory.CreateDirectory(ChromeHost.DataFolder);
            File.WriteAllText(PageFile, page, new UTF8Encoding(false));
        }

        const string Template = @"<!DOCTYPE html>
<html lang=""en""><head><meta charset=""utf-8"">
<meta http-equiv=""Content-Security-Policy"" content=""default-src 'none'; img-src data:; style-src 'unsafe-inline'; script-src 'nonce-%NONCE%'"">
<title>PageSpeed summaries</title>
<link rel=""icon"" href=""data:image/svg+xml;base64,%ICON%"">
<style>%CSS%</style></head><body>
<script type=""application/json"" id=""data"">%DATA%</script>
<script nonce=""%NONCE%"">
const app = window.chrome && window.chrome.webview;
const items = JSON.parse(document.getElementById('data').textContent);
const add = (parent, tag, text) => { const e = document.createElement(tag); e.textContent = text; parent.append(e); return e; };
const ALLOWED = 'DIV TABLE THEAD TBODY TR TH TD A SMALL SPAN'.split(' ');

for (const item of items) {
  const source = new DOMParser().parseFromString(item.html, 'text/html');
  const section = add(document.body, 'section', '');
  const header = add(section, 'header', '');
  const title = source.querySelector('h1').textContent;
  add(header, 'h1', title);
  if (app) {
    for (const [action, label] of [['folder', 'Open folder'], ['remove', 'Remove']]) {
      const button = add(header, 'button', label);
      button.className = 'action';
      button.setAttribute('aria-label', label + ': ' + title);
      button.onclick = () => app.postMessage(action + ':' + item.id);
    }
  }
  add(section, 'p', source.querySelector('p').textContent);

  // The file can come from anywhere, so only the plain table is taken from it.
  const table = document.importNode(source.querySelector('.wrap'), true);
  for (const e of [...table.querySelectorAll('*')]) {
    if (!ALLOWED.includes(e.tagName)) { e.remove(); continue; }
    for (const a of [...e.attributes]) if (a.name !== 'class' && a.name !== 'href') e.removeAttribute(a.name);
    if (e.hasAttribute('href')) {
      const url = new URL(e.getAttribute('href'), item.folder);
      if (/^(https?|file):$/.test(url.protocol)) e.href = url.href; else e.removeAttribute('href');
    }
  }
  section.append(table);
}
if (!items.length) add(document.body, 'p', 'No summaries in the list. Removed ones are still in their folders, so you can add them again.').className = 'empty';
</script></body></html>
";
    }
}

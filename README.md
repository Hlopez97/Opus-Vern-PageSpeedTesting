# PageSpeed Testing

**PageSpeed Tester** is a Windows app that runs PageSpeed tests on a list of pages, including pages
behind a password that https://pagespeed.web.dev cannot open. It runs Lighthouse, the engine behind
PageSpeed Insights, in the Chrome installed on the computer.

## Install

1. Copy `PageSpeed-Tester.zip` to the computer and extract all of it.
2. Open `PageSpeed Tester.exe`. The app is not signed, so Windows may show a warning the first time:
   choose **More info**, then **Run anyway**.

It needs 64-bit Windows 10 or 11 and Google Chrome. Everything else is in the folder. Reports open
inside the app through Microsoft Edge WebView2, which Windows 11 includes; without it they open in
the default browser.

## Use

1. Paste the links, one per line, or load a `.txt` or `.csv` file.
2. Enter a name and choose where to save. A folder with that name is created there.
3. For locked sites, click **Open Chrome to sign in**, sign in in that window, and leave it open.
4. Click **Start test**. The log shows each step, and the report opens when it finishes.

Double-click a row to open that page's full report.

### Summaries

The **Report** tab lists summaries one below the other, each with its name and time. A finished test
is added at the top. **Add another summary** adds the `summary.html` of earlier tests. **Remove** and
**Remove all** only take summaries off the list; their files stay. The list starts empty each time the
app opens.

### Settings

The **Settings** tab has the switch between the light and dark theme. Until it is used, the app
follows Windows.

**Check for updates** looks for a newer release on GitHub. **Update and restart** downloads it, closes
the app, replaces its files and opens it again. Results, settings and sign-ins stay. Version 1.0.1 and
earlier do not have this button, so install 1.0.2 by hand once.

### Sign-ins

Chrome does not let programs control its everyday profile, so the app opens Chrome with a profile of
its own. Sites you are signed in to in your normal Chrome need a sign-in here too, once. Chrome
remembers it until the site ends it, except for sites that ask for a user name and password in a
browser pop-up: those ask again each time the window is reopened.

Sign-ins are stored in `%LOCALAPPDATA%\PageSpeed Tester`. Delete that folder to remove them. While
the app's Chrome window is open, other programs on the same computer can control it, so use it only
for testing. Closing the app closes that window.

## Results

| File | Content |
|---|---|
| `summary.html` | Scores of every page, with links to the full reports |
| `summary.csv` | The same table for Excel |
| `HTML\` | The full Lighthouse reports, named `<name> Desktop Report.html` and `<name> Mobile Report.html` |
| `JSON\` | The same reports as data, with the same names |
| `log.txt` | The log of the test |

When a test has several pages, the page is added to the report name.

If the folder already exists, the new one gets the date and time in its name.

A page marked **Needs sign-in** was not tested, so a login page never gets a score.

## How close it is to PageSpeed Insights

The app uses Lighthouse's own desktop and mobile presets, which define the screen, network and CPU
conditions PageSpeed Insights uses.

Scores still vary by a few points between runs, and a fast computer gets a lower Total Blocking Time
than Google's servers. For numbers to compare, use 3 or 5 runs, the same computer, and no heavy work
during the test.

## Build

Needs Node.js 22.19 or later. The Windows part is built with the compiler included in Windows.

```powershell
.\build.ps1
```

This creates `dist\PageSpeed Tester` and `dist\PageSpeed-Tester.zip`.

To publish an update, raise `AssemblyVersion` in `src\App.cs`, build, and create a GitHub release with
the same number as its tag (such as `v1.0.3`) and `PageSpeed-Tester.zip` attached.

- `src\` is the window (WPF, C#)
- `engine\` runs Lighthouse and writes the results

# Builds dist\PageSpeed Tester and, unless -NoZip is given, dist\PageSpeed-Tester.zip.
# Needs Node.js on this computer. The computer that runs the app only needs Chrome.
param([switch]$NoZip)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$app = "$root\dist\PageSpeed Tester"
$zip = "$root\dist\PageSpeed-Tester.zip"
$net = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$webViewVersion = '1.0.4443.33'
$webView = "$root\packages\webview2-$webViewVersion"

if (-not (Test-Path "$root\engine\node_modules")) {
  Push-Location "$root\engine"
  try { npm ci --omit=dev --no-fund --no-audit; if ($LASTEXITCODE) { throw 'npm ci failed' } } finally { Pop-Location }
}

# Microsoft's WebView2 shows the reports inside the app.
if (-not (Test-Path "$webView\lib")) {
  New-Item -ItemType Directory -Force $webView | Out-Null
  $ProgressPreference = 'SilentlyContinue'
  Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$webViewVersion/microsoft.web.webview2.$webViewVersion.nupkg" -OutFile "$webView\package.zip" -UseBasicParsing
  tar -xf "$webView\package.zip" -C $webView
  if ($LASTEXITCODE) { throw 'Extracting WebView2 failed' }
}
$webViewLib = (Get-ChildItem "$webView\lib" -Directory -Filter 'net4*' | Select-Object -First 1).FullName

if (Test-Path $app) { Remove-Item -Recurse -Force $app }
New-Item -ItemType Directory -Force "$app\engine" | Out-Null

# The compiler that comes with Windows; the result runs on any Windows 10 or 11.
& "$net\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
  "/out:$app\PageSpeed Tester.exe" "/win32manifest:$root\src\app.manifest" "/win32icon:$root\src\app.ico" `
  "/resource:$root\src\MainWindow.xaml,MainWindow.xaml" "/resource:$root\src\Styles.xaml,Styles.xaml" `
  "/resource:$root\src\Theme.Dark.xaml,Theme.Dark.xaml" "/resource:$root\src\Theme.Light.xaml,Theme.Light.xaml" `
  "/lib:$net,$net\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll `
  /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll `
  "/r:$webViewLib\Microsoft.Web.WebView2.Core.dll" "/r:$webViewLib\Microsoft.Web.WebView2.Wpf.dll" `
  "$root\src\App.cs" "$root\src\ChromeHost.cs" "$root\src\ReportViewer.cs" "$root\src\SummaryList.cs" "$root\src\Theme.cs" "$root\src\Updater.cs"
if ($LASTEXITCODE) { throw 'The compiler reported errors' }

Copy-Item "$webViewLib\Microsoft.Web.WebView2.Core.dll", "$webViewLib\Microsoft.Web.WebView2.Wpf.dll", "$webView\build\native\x64\WebView2Loader.dll" $app
Copy-Item (Get-Command node.exe).Source "$app\engine\node.exe"
Copy-Item "$root\engine\*.mjs", "$root\engine\*.css", "$root\engine\*.svg", "$root\engine\package.json" "$app\engine"
robocopy "$root\engine\node_modules" "$app\engine\node_modules" /E /MT:8 /XF *.map *.d.ts /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'Copying the engine failed' }
$global:LASTEXITCODE = 0

if (-not $NoZip) {
  if (Test-Path $zip) { Remove-Item $zip }
  tar -a -c -f $zip -C "$root\dist" 'PageSpeed Tester'
  if ($LASTEXITCODE) { throw 'Creating the zip failed' }
}
Get-ChildItem "$root\dist" | Select-Object Name, @{n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }

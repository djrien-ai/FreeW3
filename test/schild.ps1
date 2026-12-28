# Herkenning (fingerprinting) tegenover de echte Edge.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class M { [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint f,int x,int y,uint d,UIntPtr e);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@
[void][M]::SetProcessDPIAware()
$A = [System.Windows.Automation.AutomationElement]; $T = [System.Windows.Automation.TreeScope]
$exe = "$env:ProgramFiles\FreeW3\FreeW3.exe"
$data = "$env:LOCALAPPDATA\FreeW3"
$global:Regels = New-Object Collections.ArrayList
function Say($t) { Write-Host "UI| $t"; [void]$global:Regels.Add("$t") }
function Klaar([string[]]$moet) { $mis = @($moet | ? { $m = $_; -not ($global:Regels | ? { $_ -match $m }) }) + @($global:Regels | ? { $_ -like 'FOUT*' }); if ($mis) { $mis | % { Write-Host "UI| NIET IN ORDE: $_" }; exit 1 }; Write-Host 'UI| in orde'; exit 0 }
function Win($title) { foreach ($w in $A::RootElement.FindAll($T::Children, [System.Windows.Automation.Condition]::TrueCondition)) { if ($w.Current.Name -like $title) { return $w } } }
function Main { Win 'FreeW3 *' }
function El($root, $prop, $value) { $root.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($prop, $value))) }
function Id($root, $id) { El $root $A::AutomationIdProperty $id }
function Nm($root, $n) { El $root $A::NameProperty $n }
function Click($e) { if (-not $e) { Say 'FOUT element niet gevonden'; return }; if (-not $e.Current.IsEnabled) { Say "FOUT uitgeschakeld: $($e.Current.Name)"; return }
  $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Status { (Id (Main) 'StatusText').Current.Name }
function Address { (Id (Main) 'AddressBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }
function Go($u) { (Id (Main) 'AddressBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($u); Click (Nm (Main) 'Go') }
function Buttons { ('AdBlockButton','VpnButton','PrivacyButton','StrictModeButton','EngineButton','BackButton','ForwardButton','FavoriteButton' | % { $b = Id (Main) $_; "$($b.Current.Name)[$($b.Current.IsEnabled)]" }) -join ' ' }
function Pro($aan) { $b = Id (Main) 'StrictModeButton'; if (($b.Current.Name -eq 'Pro: ON') -ne $aan) { Click $b; sleep 2 } }
function Shot($name) {
  $b = [System.Windows.Forms.SystemInformation]::VirtualScreen; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
  $g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.X, $b.Y, 0, 0, $bmp.Size)
  $enc = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | ? MimeType -eq 'image/jpeg'
  $p = New-Object Drawing.Imaging.EncoderParameters 1; $p.Param[0] = New-Object Drawing.Imaging.EncoderParameter ([Drawing.Imaging.Encoder]::Quality), 45L
  $ms = New-Object IO.MemoryStream; $bmp.Save($ms, $enc, $p); $s = [Convert]::ToBase64String($ms.ToArray())
  for ($i = 0; $i -lt $s.Length; $i += 4000) { Write-Host "IMG|$name|$($s.Substring($i, [Math]::Min(4000, $s.Length - $i)))" }
}
function Drag($x1, $y1, $x2, $y2) { [void][M]::SetCursorPos($x1, $y1); sleep -m 200; [M]::mouse_event(2,0,0,0,[UIntPtr]::Zero); for ($i=1;$i -le 10;$i++) { [void][M]::SetCursorPos($x1+($x2-$x1)*$i/10, $y1+($y2-$y1)*$i/10); sleep -m 40 }; [M]::mouse_event(4,0,0,0,[UIntPtr]::Zero); sleep 1 }



function Muis($x, $y) { [void][M]::SetCursorPos([int]$x, [int]$y); sleep -m 200; [M]::mouse_event(2,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(4,0,0,0,[UIntPtr]::Zero); sleep 1 }
function MuisOp($e) { $r = $e.Current.BoundingRectangle; Muis ($r.X + $r.Width / 2) ($r.Y + $r.Height / 2) }
function Dlg($name, $n = 20) { for ($i=0; $i -lt $n; $i++) { $d = El $A::RootElement $A::NameProperty $name; if ($d) { return $d }; sleep -m 500 } }
function DWin($name, $n = 20) { $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))); for ($i=0; $i -lt $n; $i++) { $d = $A::RootElement.FindFirst($T::Descendants, $c); if ($d) { return $d }; sleep -m 500 } }

# Vergelijkt wat een site ziet: FreeW3 met bescherming, zonder, en de echte Edge op dezelfde pc.
$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://+:8597/'); $l.Start()
  $page = @"
<!doctype html><title>schild</title><body>klaar<script>
const kijk = async () => { const u = navigator.userAgentData, h = u ? await u.getHighEntropyValues(['fullVersionList','platformVersion','model']) : {};
 const c = document.createElement('canvas'); c.width = 200; c.height = 50; const p = c.getContext('2d'); p.font = '18px Arial'; p.fillText('Cwm fjord', 4, 30); p.fillStyle = '#069'; p.arc(150, 25, 20, 0, 7); p.fill();
 const s = t => { let n = 0; for (const x of t) n = (Math.imul(n, 31) + x.charCodeAt(0)) | 0; return n; };
 const g = document.createElement('canvas').getContext('webgl'), e = g && g.getExtension('WEBGL_debug_renderer_info');
 return { ua: navigator.userAgent, merken: u && u.brands.map(b => b.brand + ' ' + b.version).join(' | '), volledig: h.fullVersionList && h.fullVersionList.map(b => b.brand).join(' | '), kernen: navigator.hardwareConcurrency, geheugen: navigator.deviceMemory,
  webview: !!(window.chrome && chrome.webview), chrome: window.chrome && Object.keys(chrome).join(), canvas: s(c.toDataURL()), kaart: e && g.getParameter(e.UNMASKED_RENDERER_WEBGL), talen: navigator.languages.join(), gpc: navigator.globalPrivacyControl, dnt: navigator.doNotTrack,
  plugins: navigator.plugins.length, pdf: navigator.pdfViewerEnabled, webdriver: navigator.webdriver, scherm: [screen.width, screen.height, outerWidth - innerWidth].join(), vensters: Object.getOwnPropertyNames(window).length }; };
const stuur = (wie, wat) => fetch('/meld?wie=' + wie, { method: 'POST', body: JSON.stringify(wat) });
kijk().then(async w => { await stuur(top === window ? 'pagina' : 'kader', w);
 if (top === window) { const f = document.createElement('iframe'); f.src = 'http://localhost:8597/kader'; document.body.append(f);
  const k = new Worker(URL.createObjectURL(new Blob(['postMessage({merken:navigator.userAgentData&&navigator.userAgentData.brands.map(b=>b.brand).join(" | "),kernen:navigator.hardwareConcurrency})']))); k.onmessage = m => stuur('worker', m.data); } });
</script>
"@
  while ($true) { $c = $l.GetContext(); $r = $c.Request; $u = $r.Url.AbsolutePath
    if ($u -eq '/meld') { $t = (New-Object IO.StreamReader($r.InputStream)).ReadToEnd(); Add-Content C:\schild.txt "$($r.QueryString['wie'])  $t" }
    elseif ($u -ne '/favicon.ico') { Add-Content C:\schild.txt "kop $u  $(($r.Headers.AllKeys | % { "$_=$($r.Headers[$_])" }) -join ' ;; ')" }
    $b = [Text.Encoding]::UTF8.GetBytes($page); $c.Response.ContentType = 'text/html; charset=utf-8'; $c.Response.AddHeader('Accept-CH', 'Sec-CH-UA-Full-Version-List'); $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close() } }
sleep 4
function Toon($naam) { sleep 8; Say "--- $naam"; if (Test-Path C:\schild.txt) { Get-Content C:\schild.txt | % { Say "  $_" }; Remove-Item C:\schild.txt } else { Say 'FOUT niets gemeld' } }
Say '== herkenning: echte Edge'
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"; Say "versie $((Get-Item $edge).VersionInfo.ProductVersion)"
$e = Start-Process $edge -ArgumentList '--no-first-run','--user-data-dir=C:\edgeproef','http://127.0.0.1:8597/' -PassThru; sleep 12; Toon 'Edge'
Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2
Say '== herkenning: FreeW3'
$p = Start-Process $exe -PassThru; sleep 25; Go 'http://127.0.0.1:8597/'; Toon 'beschermd'; Shot 'sc-pagina'
Go 'http://127.0.0.1:8597/?weer'; Toon 'herladen, zelfde sessie'
$b = Id (Main) 'PrivacyButton'; $r = $b.Current.BoundingRectangle; [void][M]::SetCursorPos([int]($r.X + 20), [int]($r.Y + 10)); [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 1; Shot 'sc-menu'
$m = El $A::RootElement $A::NameProperty 'Turn off fingerprint protection on this site'; if ($m) { MuisOp $m } else { Say 'FOUT geen menukeuze' }; Toon 'uit op deze site'; Say (Status)
$p.Kill(); sleep 3; $p = Start-Process $exe -PassThru; sleep 25; Go 'http://localhost:8597/'; Toon 'nieuwe sessie, andere site'
Say '== firewall: toelaten vanaf de pagina'
Say "adres: $(Address)"
$p.Kill(); Stop-Job $srv; Remove-Job $srv -Force
if ($global:Regels | ? { $_ -match '^  (kop|pagina|kader|worker) .*WebView2' }) { Say 'FOUT de motor verraadt zich' }
$i = [Array]::IndexOf(@($global:Regels), '--- beschermd'); $deel = @($global:Regels)[($i + 1)..($i + 12)]
$k = @('pagina','worker' | % { $w = $_; ($deel | ? { $_ -match "^  $w  .*""kernen"":(\d+)" } | select -First 1) -replace '^.*"kernen":(\d+).*$','$1' }); Say "kernen: pagina $($k[0]), worker $($k[1]), gelijk $($k[0] -and $k[0] -eq $k[1])"
Klaar @('gelijk True', '--- beschermd', '^  pagina  .*"webview":false', '^  kader  ', '--- nieuwe sessie, andere site')

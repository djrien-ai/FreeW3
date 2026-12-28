# Hardnekkige reclame: scripts, vervangbestanden en verbergen op tekst.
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


function Val($w, $id, $v) { $x = (Id $w $id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern); if ($PSBoundParameters.ContainsKey('v')) { $x.SetValue($v) } else { $x.Current.Value } }
Say '== hardnekkige reclame'
$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8596/'); $l.Prefixes.Add('http://127.0.0.1:8596/'); $l.Start()
  $kop = '<!doctype html><title>bezig</title><script>window.adblockOn=true;window.uit={};uit.set=String(window.adblockOn);try{window.reclame={laad:1};reclame.laad;uit.aopr="gelezen"}catch(e){uit.aopr="gestopt"}</script>'
  $pagina = $kop + '<script src="http://127.0.0.1:8596/ad.js" onload="uit.vervang=window.echt?1:0" onerror="uit.vervang=2"></script><script src="http://127.0.0.1:8596/erg.js" onload="uit.blok=0" onerror="uit.blok=1"></script><div id=s>Gesponsord bericht</div><div id=g>Gewoon bericht</div><iframe src="http://127.0.0.1:8596/kader"></iframe><script>onmessage=e=>uit.kader=e.data;setTimeout(()=>{uit.tekst=getComputedStyle(s).display+"/"+getComputedStyle(g).display;document.title="set="+uit.set+" aopr="+uit.aopr+" vervang="+uit.vervang+" blok="+uit.blok+" kader="+uit.kader+" tekst="+uit.tekst},2500)</script>'
  while ($true) { $c = $l.GetContext(); $u = $c.Request.Url.AbsolutePath; $t = $pagina; $c.Response.ContentType = 'text/html'
    if ($u -like '*.js') { $c.Response.ContentType = 'text/javascript'; $t = 'window.echt=1' } elseif ($u -eq '/kader') { $t = '<script>window.kader=1;parent.postMessage(window.kader,"*")</script>' }
    $b = [Text.Encoding]::UTF8.GetBytes($t); try { $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close() } catch {} } }
function Titel { ((Id (Main) 'TabList').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | % { $_.Current.Name } | ? { $_.Length -gt 1 }) -join ' | ' }
Get-Process FreeW3 -ErrorAction SilentlyContinue | Stop-Process -Force; sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force "$data\filters" | Out-Null; $enc = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllText("$data\filters\eigen-filters.txt", "localhost##+js(set, adblockOn, false)`nlocalhost##+js(aopr, reclame.laad)`n127.0.0.1##+js(set, kader, 5)`n||127.0.0.1:8596/ad.js`$script,redirect=noopjs`n||127.0.0.1:8596/erg.js`$script`nlocalhost##div:has-text(Gesponsord)`n", $enc)
$p = Start-Process $exe -PassThru; sleep 45; Say "titel venster: $((Main).Current.Name)"; Go 'http://localhost:8596/'; sleep 8; Say "aan: $(Titel)"; Shot 're-aan'
Go 'http://localhost:8596/?twee'; sleep 6; Say "nog eens: $(Titel)"
$ub = Get-ChildItem "$data\filters" -Filter '*.txt'; foreach ($f in $ub) { $x = [IO.File]::ReadAllText($f.FullName); Say "lijst $($f.Name) $([int]($f.Length/1KB)) kB scripts=$([regex]::Matches($x, '##\+js\(').Count) nog in te voegen=$([regex]::Matches($x, '(?m)^!#include').Count) begin=$($x.Substring(0,[Math]::Min(60,$x.Length)) -replace '\s+',' ')" }
Say "scripts samen: $(($ub | % { [regex]::Matches([IO.File]::ReadAllText($_.FullName), '##\+js\(').Count } | measure -Sum).Sum -gt 5000)"
Click (Id (Main) 'AdBlockButton'); sleep 6; Go 'http://localhost:8596/?uit'; sleep 7; Say "uit: $(Titel)"; Click (Id (Main) 'AdBlockButton'); sleep 5
foreach ($u in 'https://www.youtube.com/','https://www.hln.be/','https://www.nieuwsblad.be/','https://www.twitch.tv/') { Go $u; sleep 14; Say "echt: $(Titel) | $(Status)"; Shot "re-$(([Uri]$u).Host.Split('.')[1])" }
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "FOUT crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
$p.Kill(); Stop-Job $srv; Remove-Job $srv -Force; sleep 2; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
Klaar @('titel venster: FreeW3 Browser beta \d+\.\d+\.\d+', 'aan: .*set=false aopr=gestopt vervang=0 blok=1 kader=5 tekst=none/block', 'nog eens: .*set=false aopr=gestopt vervang=0 blok=1 kader=5 tekst=none/block', 'uit: .*set=true aopr=gelezen vervang=1 blok=0 kader=1 tekst=block/block', 'scripts samen: True')

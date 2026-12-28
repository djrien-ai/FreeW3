# Een torrent bekijken met VLC terwijl hij nog binnenkomt.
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
function Menu($naam) { $e = $null; for ($i = 0; $i -lt 6 -and -not $e; $i++) { if (-not (El $A::RootElement $A::AutomationIdProperty 'Tool_help')) { Click (Id (Main) 'ToolsButton') }; sleep 1; $e = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ? { $_.Current.AutomationId -match '^(Tool_|FirewallButton)' -and $_.Current.Name -like $naam } | select -First 1 }; if ($e) { Click $e } else { Say "FOUT niet in de Toolbox: $naam" }; sleep 3 }
function Dialoog($titel, $pad) { $d = Dlg $titel 30; if (-not $d) { Say "FOUT geen venster $titel"; Shot 'none'; return }; sleep 1; Toets ('^a' + $pad.Replace('~','{~}')); Toets '{ENTER}'; sleep 3 }
function Lijst { (Id (Main) 'List').FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem))) | % { $_ } }
function Toets($k) { [System.Windows.Forms.SendKeys]::SendWait($k); sleep 1 }
function Naam($id) { $x = Id (Main) $id; if ($x) { $x.Current.Name } }
Say '== torrent bekijken met VLC'
choco install aria2 ffmpeg -y --no-progress 2>&1 | select -Last 3 | % { Say "choco $_" }; $env:Path += ';C:\ProgramData\chocolatey\bin'
$bron = 'C:\film'; New-Item -ItemType Directory -Force $bron | Out-Null
ffmpeg -v error -y -f lavfi -i 'testsrc2=size=1280x720:rate=25' -f lavfi -i 'sine=frequency=440' -t 180 -c:v libx264 -preset ultrafast -b:v 2500k -c:a aac "$bron\film.mkv" 2>&1 | select -First 3 | % { Say "ffmpeg $_" }
$b = [IO.File]::ReadAllBytes("$bron\film.mkv"); Say "film: $([int]($b.Length/1MB)) MB"
$stuk = 262144; $sha = [Security.Cryptography.SHA1]::Create(); $h = New-Object IO.MemoryStream; for ($i = 0; $i -lt $b.Length; $i += $stuk) { $x = $sha.ComputeHash($b, $i, [Math]::Min($stuk, $b.Length - $i)); $h.Write($x, 0, 20) }
$uit = New-Object IO.MemoryStream; function T($s) { $y = [Text.Encoding]::ASCII.GetBytes($s); $uit.Write($y, 0, $y.Length) }
T "d8:announce30:http://127.0.0.1:8600/announce4:infod6:lengthi$($b.Length)e4:name8:film.mkv12:piece lengthi${stuk}e6:pieces$($h.Length):"; $y = $h.ToArray(); $uit.Write($y, 0, $y.Length); T 'ee'; [IO.File]::WriteAllBytes("$bron\film.torrent", $uit.ToArray())
$track = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://127.0.0.1:8600/'); $l.Start(); $n = 0
  while ($true) { $c = $l.GetContext(); $n++; $o = New-Object IO.MemoryStream; $y = [Text.Encoding]::ASCII.GetBytes('d8:intervali5e12:min intervali5e5:peers6:'); $o.Write($y, 0, $y.Length); $o.Write([byte[]](203, 0, 113, 5, 27, 87), 0, 6); $o.WriteByte(101)
    $y = $o.ToArray(); $c.Response.ContentType = 'text/plain'; $c.Response.OutputStream.Write($y, 0, $y.Length); $c.Response.Close(); Set-Content C:\track.txt $n } }
# FreeW3 weigert bronnen op het eigen netwerk: de zaaier krijgt hier een openbaar proefadres.
New-NetIPAddress -IPAddress 203.0.113.5 -PrefixLength 32 -InterfaceAlias 'Loopback Pseudo-Interface 1' -ErrorAction SilentlyContinue | Out-Null; sleep 4; Say "proefadres bereikbaar: $(Test-Connection 203.0.113.5 -Count 1 -Quiet)"
$zaai = Start-Process aria2c -ArgumentList '--seed-ratio=0','--dir=C:\film','--check-integrity=true','--listen-port=6999','--enable-dht=false','--bt-enable-lpd=false','--max-upload-limit=700K','C:\film\film.torrent' -PassThru -WindowStyle Hidden; sleep 5; Say "zaaier loopt: $(-not $zaai.HasExited)"
New-Item -ItemType Directory -Force $data | Out-Null; [IO.File]::WriteAllText("$data\settings.json", '{"SettingsVersion":13,"AutoUpdateEngine":false,"IctBasics":false,"AdBlockEnabled":false,"FilterLists":[],"TorrentOnlyVpn":false}', (New-Object Text.UTF8Encoding $false))
$p = Start-Process $exe -PassThru; sleep 25; Menu 'Components'; Click (Id (Main) 'VLCAdd'); for ($i = 0; $i -lt 90; $i++) { sleep 2; $s = Naam 'VLCState'; if ($s -match 'Added|Could not|Stopped') { break } }; Say "vlc: $s"
Menu 'Torrents'; Click (Id (Main) 'FileButton'); Dialoog 'Torrent file' 'C:\film\film.torrent'; $w = DWin 'Add torrent'; Click (Id $w 'OkButton'); sleep 3
(Lijst | select -First 1).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1
sleep 12
function Stand { ((Lijst | select -First 1).FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name }) -join ', ' }
Say "bezig: $(Stand); tracker gevraagd: $(Get-Content C:\track.txt -ErrorAction SilentlyContinue)"; Shot 'fi-bezig'
(Id (Main) 'FilesTab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 2; $f = (Id (Main) 'FileList').FindFirst($T::Children, (New-Object System.Windows.Automation.OrCondition((New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)), (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem)))))
$f.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); sleep 1; Click (Id (Main) 'PlayFile')
for ($i = 0; $i -lt 30; $i++) { sleep 2; $t1 = Naam 'TimeText'; if ($t1 -match '^0:0[2-9]|^0:[1-5]|^00:0[2-9]|^00:[1-5]') { break } }; Say "speelt na $($i*2) s: $t1 | $(Status)"; Shot 'fi-speelt'; sleep 6; $t2 = Naam 'TimeText'; Say "loopt door: $($t2 -ne $t1) $t2"
(Id (Main) 'TimeSlider').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(120000); for ($i = 0; $i -lt 30; $i++) { sleep 2; $t3 = Naam 'TimeText'; if ($t3 -match '^0?2:0[2-9]') { break } }; Say "gesprongen na $($i*2) s: $t3"; Shot 'fi-sprong'
Menu 'Torrents'; Say "nog bezig: $(Stand)"
Say "leesbaar op schijf: $(@(Get-ChildItem $data -Recurse -File -ErrorAction SilentlyContinue | ? { $_.Length -gt 1MB } | ? { try { $r = [IO.File]::Open($_.FullName, 'Open', 'Read', 'ReadWrite'); $q = New-Object byte[] 4; [void]$r.Read($q, 0, 4); $r.Close(); $q[0] -eq 0x1A -and $q[1] -eq 0x45 } catch { $false } }).Count)"
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='.NET Runtime' } -MaxEvents 2 -ErrorAction SilentlyContinue | % { Say "FOUT crash: $($_.Message.Substring(0,[Math]::Min(900,$_.Message.Length)) -replace '\s+',' ')" }
$p.Kill(); $zaai.Kill(); Stop-Job $track; Remove-Job $track -Force; sleep 3; Remove-Item $data, C:\film -Recurse -Force -ErrorAction SilentlyContinue
Klaar @('vlc: .*Added', 'loopt door: True', 'gesprongen na .* s: 0?2:0', 'leesbaar op schijf: 0')

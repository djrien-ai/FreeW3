# Gesloten tabbladen terug, verdergaan na een herstart, en toestemmingen per site.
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
Say '== tabbladen en toestemmingen'
$srv = Start-Job { $l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:8596/'); $l.Start(); while ($true) { $c = $l.GetContext(); $c.Response.ContentType = 'text/html'; $pad = $c.Request.Url.AbsolutePath.Trim('/'); $js = if ($pad -eq 'melding') { '<script>document.title="wacht";Notification.requestPermission().then(x=>document.title="melding "+x)</script>' } else { '' }; $b = [Text.Encoding]::UTF8.GetBytes("<title>$pad</title><h1>$pad</h1>$js"); $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close() } }
function Titel { ((Id (Main) 'TabList').FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | % { $_.Current.Name }) -join ' | ' }
function Toets($k) { (Id (Main) 'AddressBox').SetFocus(); [System.Windows.Forms.SendKeys]::SendWait($k); sleep 4 }
function Balk { $x = Id (Main) 'RightsText'; if ($x) { $x.Current.Name } else { '(geen balk)' } }
$p = Start-Process $exe -PassThru; sleep 40; Go 'http://localhost:8596/een'; sleep 4; Toets '^t'; Go 'http://localhost:8596/twee'; sleep 4; Say "open: $(Titel)"
Toets '^w'; Say "na sluiten: $(Titel)"; Toets '^+t'; Say "terug: $(Titel)"; Say "standaard niets op schijf: $(-not (Test-Path "$data\tabbladen.dat"))"
Go 'http://localhost:8596/melding'; sleep 4; Say "vraag: $(Balk)"; Shot 'ta-vraag'; Click (Id (Main) 'RightsOnceButton'); sleep 2; Say "nu toegestaan: $(Titel); balk: $(Balk)"
Go 'http://localhost:8596/melding'; sleep 4; Say "vraagt opnieuw: $(Balk)"; Click (Id (Main) 'RightsBlockButton'); sleep 2; Say "geweigerd: $(Titel)"
Go 'http://localhost:8596/melding'; sleep 4; Say "onthouden: $(Titel); balk: $(Balk)"
$r = (Id (Main) 'PrivacyButton').Current.BoundingRectangle; [void][M]::SetCursorPos([int]($r.X + 20), [int]($r.Y + 10)); [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); sleep 1; MuisOp (El $A::RootElement $A::NameProperty 'Site permissions'); sleep 3; Shot 'ta-lijst'; Say (Id (Main) 'RightsState').Current.Name
[void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); $p.WaitForExit(20000) | Out-Null
$s = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json; Say "regel: $($s.SiteRights | ConvertTo-Json -Compress)"; $s.RestoreTabs = $true; [IO.File]::WriteAllText("$data\settings.json", ($s | ConvertTo-Json -Depth 9)) # Zonder BOM.
$p = Start-Process $exe -PassThru; sleep 25; Go 'http://localhost:8596/een'; sleep 4; Toets '^t'; Go 'http://localhost:8596/twee'; sleep 4
[void](Main).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); $p.WaitForExit(20000) | Out-Null
$ruw = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes("$data\tabbladen.dat")); Say "adres leesbaar op schijf: $($ruw.Contains('localhost'))"
$p = Start-Process $exe -PassThru; sleep 25; Say "na herstart: $(Titel)"; Shot 'ta-herstart'
$p.Kill(); sleep 2; $p = Start-Process $exe -PassThru; sleep 25; Say "na een crash: $(Titel)"
$p.Kill(); Stop-Job $srv; Remove-Job $srv -Force
Klaar @('na sluiten: een$', 'terug: een \| twee$', 'standaard niets op schijf: True', 'vraag: .*wants to send you notifications', 'melding granted', 'geweigerd: .*denied', 'onthouden: .*denied', 'regel: .*Notifications.*false', 'adres leesbaar op schijf: False', 'na herstart: een \| twee', 'na een crash: een \| twee')

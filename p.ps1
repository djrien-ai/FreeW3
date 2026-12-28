$ErrorActionPreference='Continue'; function S($t){ Write-Host "UI| $t" }
gh release download v1.17.2 -R sandboxie-plus/Sandboxie -p '*Classic-x64*' -p '*checksum*' -D s 2>&1 | Out-Null
if (-not (Test-Path s\*.exe)) { $tag = (gh release list -R sandboxie-plus/Sandboxie --exclude-pre-releases -L 1 --json tagName | ConvertFrom-Json)[0].tagName; S "tag $tag"; gh release download $tag -R sandboxie-plus/Sandboxie -p '*Classic-x64*' -p '*checksum*' -D s }
$i = Get-Item s\*Classic-x64*.exe; S "$($i.Name) $($i.Length)"; Get-ChildItem s | % { S $_.Name }
Start-Process $i.FullName '/S /install' -Wait; $d = "$env:ProgramFiles\Sandboxie"; S "start: $(Test-Path $d\Start.exe) ini: $(Test-Path $d\SbieIni.exe)"
$b='FreeW3Check'
function Ini($k,$v,$how='set'){ & "$d\SbieIni.exe" $how $b $k $v; if($LASTEXITCODE){ S "ini $k $LASTEXITCODE" } }
Ini Enabled y; Ini ConfigLevel 10; Ini AutoRecover n; Ini BlockNetworkFiles y; Ini ClosedFilePath InternetAccessDevices; foreach($p in '%Personal%','%Desktop%','%Local AppData%\FreeW3','%AppData%\Mozilla'){ Ini ClosedFilePath $p append }; Ini NotifyInternetAccessDenied n; Ini FileRootPath 'C:\fw3box'
& "$d\Start.exe" /reload; Start-Sleep 2; S "conf: $((& "$d\SbieIni.exe" query $b '*') -join ',')"; Get-Content C:\Windows\Sandboxie.ini -ErrorAction SilentlyContinue | % { S "  $_" }
Set-Content "$env:USERPROFILE\Documents\geheim.txt" 'KROKODIL'
$cs = @'
using System; using System.IO; using System.Net; using Microsoft.Win32; using System.Diagnostics;
class P { static void T(string n, Action a){ try { a(); File.AppendAllText("C:\\verslag.txt", n+" ok\r\n"); } catch(Exception e){ File.AppendAllText("C:\\verslag.txt", n+" "+e.GetType().Name+" "+e.Message+"\r\n"); } }
 static void Main(){ T("admin", ()=>{ if(!new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)) throw new Exception("nee"); });
 T("net", ()=>{ using(var w=new WebClient()) w.DownloadString("http://example.com/"); }); T("dns", ()=>Dns.GetHostAddresses("example.com"));
 T("doc", ()=>File.ReadAllText(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)+"\\geheim.txt"));
 T("run", ()=>Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run").SetValue("Kwaad","C:\\kwaad.exe"));
 T("runlm", ()=>Registry.LocalMachine.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run").SetValue("Kwaad2","C:\\kwaad.exe"));
 T("hosts", ()=>File.AppendAllText("C:\\Windows\\System32\\drivers\\etc\\hosts","\r\n1.2.3.4 bank.be"));
 T("pf", ()=>{ Directory.CreateDirectory("C:\\Program Files\\Kwaad"); File.WriteAllText("C:\\Program Files\\Kwaad\\a.txt","x"); });
 T("svc", ()=>{ var p=Process.Start(new ProcessStartInfo("sc.exe","create KwaadSvc binPath= C:\\kwaad.exe start= auto"){UseShellExecute=false}); p.WaitForExit(); if(p.ExitCode!=0) throw new Exception("sc "+p.ExitCode); });
 T("task", ()=>{ var p=Process.Start(new ProcessStartInfo("schtasks.exe","/create /tn Kwaad /tr calc.exe /sc onlogon /f"){UseShellExecute=false}); p.WaitForExit(); if(p.ExitCode!=0) throw new Exception("t "+p.ExitCode); });
 Process.Start(new ProcessStartInfo("ping.exe","-n 60 127.0.0.1"){UseShellExecute=false}); } }
'@
Set-Content p.cs $cs; & C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /out:kwaad.exe p.cs
$t=[Diagnostics.Stopwatch]::StartNew(); $x = Start-Process "$d\Start.exe" "/box:$b /silent /wait `"$pwd\kwaad.exe`"" -PassThru; [void]$x.WaitForExit(60000); S "exe klaar $($t.Elapsed.TotalSeconds) code $($x.ExitCode)"
S "pids: $((& "$d\Start.exe" /box:$b /listpids | Out-String) -replace '\s+',' ')"
S "buiten: verslag $(Test-Path C:\verslag.txt) run $((Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run -ErrorAction SilentlyContinue).Kwaad) hosts $((gc C:\Windows\System32\drivers\etc\hosts) -match 'bank') svc $([bool](Get-Service KwaadSvc -ErrorAction SilentlyContinue)) task $([bool](Get-ScheduledTask Kwaad -ErrorAction SilentlyContinue))"
Get-ChildItem C:\fw3box -Recurse -File -Force -ErrorAction SilentlyContinue | select -First 60 | % { S "  $($_.FullName) $($_.Length)" }
Get-Content C:\fw3box\drive\C\verslag.txt -ErrorAction SilentlyContinue | % { S "  > $_" }
Get-ChildItem Registry::HKEY_USERS | ? { $_.Name -match 'Sandbox' } | % { S "hive $($_.Name)"; Get-ChildItem "Registry::$($_.Name)" -Recurse -ErrorAction SilentlyContinue | ? { $_.Name -match 'CurrentVersion\\Run$|Services\\Kwaad' } | % { S "   $($_.Name): $($_.Property -join ',')" } }
& "$d\Start.exe" /box:$b /terminate; Start-Sleep 3; & "$d\Start.exe" /box:$b /silent delete_sandbox_silent; Start-Sleep 5; S "na wissen: $(Test-Path C:\fw3box)"
gh release download v0.21.1 -R enasnimai/FreeW3 -p '*.msi' -D m; $m = (Get-Item m\*.msi).FullName; $t.Restart(); $x = Start-Process "$d\Start.exe" "/box:$b /silent /wait msiexec.exe /i `"$m`" /qn /l*v C:\msi.log" -PassThru; [void]$x.WaitForExit(240000); S "msi klaar $($t.Elapsed.TotalSeconds) code $($x.ExitCode) buiten: $(Test-Path "$env:ProgramFiles\FreeW3")"
Get-ChildItem C:\fw3box -Recurse -File -Force -ErrorAction SilentlyContinue | group { $_.DirectoryName } | sort Count -Descending | select -First 12 | % { S "  $($_.Count) $($_.Name)" }; Get-Content C:\fw3box\drive\C\msi.log -ErrorAction SilentlyContinue | select -Last 12 | % { S "  log $_" }
& "$d\Start.exe" /box:$b /terminate; Start-Sleep 2; & "$d\Start.exe" /box:$b /silent delete_sandbox_silent; Start-Sleep 5
$s = @'
[DllImport("amsi.dll", CharSet=CharSet.Unicode)] public static extern int AmsiInitialize(string n, out IntPtr c);
[DllImport("amsi.dll", CharSet=CharSet.Unicode)] public static extern int AmsiScanBuffer(IntPtr c, byte[] b, uint l, string n, IntPtr s, out int r);
'@
$am = Add-Type -MemberDefinition $s -Name A -Namespace Z -PassThru; $c=[IntPtr]::Zero; S "amsi init $($am::AmsiInitialize('FreeW3',[ref]$c))"
foreach($q in @{n='eicar';b=[Text.Encoding]::ASCII.GetBytes('X5O!P%@AP[4\PZX54(P^)7CC)7}$' + 'EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*')},@{n='amsitest';b=[Text.Encoding]::Unicode.GetBytes('AMSI Test Sample: 7e72c3ce-861b-4339-8740-0ac1484c1386')},@{n='gewoon';b=[IO.File]::ReadAllBytes("$pwd\kwaad.exe")}){ $r=0; $h=$am::AmsiScanBuffer($c,$q.b,$q.b.Length,$q.n,[IntPtr]::Zero,[ref]$r); S "$($q.n) hr $('{0:x}' -f $h) r $r" }
S "defender: $((Get-MpComputerStatus | select AMServiceEnabled,RealTimeProtectionEnabled,AntivirusEnabled | Out-String) -replace '\s+',' ')"
$u = Get-ChildItem "$d\*" -Include *.exe | % Name; S ($u -join ' '); Start-Process $i.FullName '/S /remove' -Wait; Start-Sleep 3; S "weg: $(-not (Test-Path $d\Start.exe)) svc $([bool](Get-Service SbieSvc -ErrorAction SilentlyContinue))"

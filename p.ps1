$ErrorActionPreference='Continue'; function S($t){ Write-Host "UI| $t" }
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

$n = @'
using System; using System.Runtime.InteropServices; using Microsoft.Win32; using Microsoft.Win32.SafeHandles;
public static class H { [DllImport("advapi32.dll", CharSet=CharSet.Unicode)] static extern int RegLoadAppKey(string f, out IntPtr k, int sam, int o, int r);
 static void W(RegistryKey k, string p, int d){ foreach(var v in k.GetValueNames()){ var x=k.GetValue(v,"",RegistryValueOptions.DoNotExpandEnvironmentNames); Console.WriteLine("UI|   "+p+" : "+v+" = "+(x is byte[]?"(bin "+((byte[])x).Length+")":x is string[]?string.Join(";",(string[])x):x.ToString())); } foreach(var s in k.GetSubKeyNames()) try{ using(var q=k.OpenSubKey(s)) W(q,p+"\\"+s,d+1);}catch(Exception e){Console.WriteLine("UI|   "+p+"\\"+s+" "+e.Message);} }
 public static void Dump(string f){ IntPtr k; int r=RegLoadAppKey(f,out k,0x20019,0,0); Console.WriteLine("UI| hive "+r); if(r==0) using(var q=RegistryKey.FromHandle(new SafeRegistryHandle(k,true))) W(q,"",0); } }
'@
Add-Type $n
function Einde($wat, $dump) { & "$d\Start.exe" /box:$b /terminate; Start-Sleep 4; Copy-Item C:\fw3box\RegHive "C:\hive-$wat" -ErrorAction SilentlyContinue; if ($dump) { [H]::Dump("C:\hive-$wat") }; & "$d\Start.exe" /box:$b /silent delete_sandbox_silent; for($q=0;$q -lt 30 -and (Test-Path C:\fw3box);$q++){ Start-Sleep 1 }; S "$wat gewist na $q s: $(-not (Test-Path C:\fw3box))" }
Get-ChildItem 'C:\Users\Public\Desktop',"$env:USERPROFILE\Desktop",'C:\ProgramData\Microsoft\Windows\Start Menu\Programs' | ? { $_.Name -match 'andbox' } | % { S "over: $($_.FullName)" }; S "run: $((Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run -ErrorAction SilentlyContinue) -replace '\s+',' ') procs $((Get-Process Sbie* | % Name) -join ',')"
$tag2 = 'https://api.github.com/repos/sandboxie-plus/Sandboxie/releases/latest'; $r = Invoke-RestMethod $tag2 -Headers @{Authorization="Bearer $env:GH_TOKEN"}; S "laatste $($r.tag_name): $(($r.assets | % name) -join ' ')"
$x = Start-Process "$d\Start.exe" "/box:$b /silent /wait `"$pwd\kwaad.exe`"" -PassThru; [void]$x.WaitForExit(60000); Einde 'gewoon' $true
gh release download v0.21.1 -R enasnimai/FreeW3 -p '*.msi' -D m; $m = (Get-Item m\*.msi).FullName
Ini DropAdminRights y; Ini FakeAdminRights y; & "$d\Start.exe" /reload; Start-Sleep 2
$x = Start-Process "$d\Start.exe" "/box:$b /silent /wait `"$pwd\kwaad.exe`"" -PassThru; [void]$x.WaitForExit(60000); Get-Content C:\fw3box\drive\C\verslag.txt -ErrorAction SilentlyContinue | % { S "  nep> $_" }; Einde 'nep' $false
$x = Start-Process "$d\Start.exe" "/box:$b /silent /wait msiexec.exe /i `"$m`" /qn /l*v C:\msi.log" -PassThru; [void]$x.WaitForExit(120000); S "msi nep code $($x.ExitCode) exe $(Test-Path 'C:\fw3box\drive\C\Program Files\FreeW3\FreeW3.exe')"; Get-Content C:\fw3box\drive\C\msi.log -ErrorAction SilentlyContinue | sls 'error|return value 3' | select -First 6 | % { S "  log $_" }; Einde 'msinep' $false
Ini MsiInstallerExemptions y; & "$d\Start.exe" /reload; Start-Sleep 2
$x = Start-Process "$d\Start.exe" "/box:$b /silent /wait msiexec.exe /i `"$m`" /qn" -PassThru; [void]$x.WaitForExit(120000); S "msi nep+ code $($x.ExitCode) exe $(Test-Path 'C:\fw3box\drive\C\Program Files\FreeW3\FreeW3.exe')"; Einde 'msinep2' $true
$e = 'X5O!P%@AP[4\PZX54(P^)7CC)7}$' + 'EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*'; [IO.File]::WriteAllText("$pwd\eicar.com", $e); foreach ($f in 'eicar.com','kwaad.exe') { $uit = & "$env:ProgramFiles\Windows Defender\MpCmdRun.exe" -Scan -ScanType 3 -File "$pwd\$f" -DisableRemediation; S "mp $f $LASTEXITCODE $($uit -join ' ')" }
$t=[Diagnostics.Stopwatch]::StartNew(); $x = Start-Process $i.FullName '/S /remove' -PassThru -Wait; S "weg code $($x.ExitCode)"; for($q=0;$q -lt 90 -and ((Test-Path $d\Start.exe) -or (Get-Service SbieSvc -ErrorAction SilentlyContinue));$q++){ Start-Sleep 1 }; S "weg na $($t.Elapsed.TotalSeconds): $(-not (Test-Path $d\Start.exe)) svc $([bool](Get-Service SbieSvc -ErrorAction SilentlyContinue)) procs $((Get-Process | ? { $_.Name -match 'Sandboxie|Sbie|KmdUtil' } | % Name) -join ',')"
Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Sandboxie*' -ErrorAction SilentlyContinue | % { S "un $($_.UninstallString)" }

# Tijdelijk: maten en controlesommen.
$ProgressPreference = 'SilentlyContinue'; $ErrorActionPreference = 'Continue'; function Say($t) { Write-Host "UI| $t" }
Say '== zeta'
foreach ($f in 'soffice.js','soffice.wasm','soffice.data','soffice.data.js.metadata') { & pwsh -NoProfile -Command "`$ProgressPreference='SilentlyContinue'; Invoke-WebRequest 'https://cdn.zetaoffice.net/zetaoffice_latest/$f' -OutFile '$f'"; Say "$f $((Get-Item $f).Length) $((Get-FileHash $f).Hash)" }
$js = Get-Content soffice.js -Raw; foreach ($p in 'uno_scripts','new Function','importScripts','new Worker','navigator.clipboard','Module\["FS"\]','window.FS','\.data"') { foreach ($m in [regex]::Matches($js, ".{0,160}$p.{0,200}") | select -First 3) { Say "  [$p] $($m.Value)" } }
foreach ($u in '24.2.8.0.beta1/wasm/','24.2.8.0/wasm/','24.2.8.0.beta1/','25.2/','zetaoffice_24.2.8/','versions.json') { Say "$u $(& curl.exe -sIL -o NUL -w '%{http_code}' "https://cdn.zetaoffice.net/$u")" }
Say '== vertaling'
$base = (Invoke-RestMethod 'https://firefox.settings.services.mozilla.com/v1/').capabilities.attachments.base_url
$d = (Invoke-RestMethod 'https://firefox.settings.services.mozilla.com/v1/buckets/main/collections/translations-models-v2/records').data
$d | group { "$($_.sourceLanguage)>$($_.targetLanguage) $($_.architecture)" } | % { "$($_.Name)=$([math]::Round(($_.Group.attachment.size | measure -Sum).Sum / 1MB))" } | Out-String -Width 9000 | % { $_ -split "`r?`n" } | ? { $_ } | sort | Out-String | % { ($_ -split "`r?`n") -join ', ' } | % { for ($i = 0; $i -lt $_.Length; $i += 900) { Say $_.Substring($i, [math]::Min(900, $_.Length - $i)) } }
$d | ? { $_.sourceLanguage -eq 'nl' -or $_.targetLanguage -eq 'nl' } | % { Say ($_ | ConvertTo-Json -Compress -Depth 5) }
Say '== sandboxie'
$r = Invoke-RestMethod 'https://api.github.com/repos/sandboxie-plus/Sandboxie/releases?per_page=4'; $r | % { Say "$($_.tag_name) $($_.prerelease) :: $(($_.assets | % { "$($_.name) $($_.size)" }) -join '; ')" }
$a = $r | ? { -not $_.prerelease } | select -First 1; $c = $a.assets | ? { $_.name -like 'Sandboxie-Classic-x64*' }; Invoke-WebRequest $c.browser_download_url -OutFile sbie.exe; $s = Get-AuthenticodeSignature sbie.exe; Say "$($c.name) $($s.Status) $($s.SignerCertificate.Subject)"
$z = Start-Process .\sbie.exe '/S','/install' -Wait -PassThru; Say "installatie $($z.ExitCode)"; sleep 5
Say "map: $((Get-ChildItem "$env:ProgramFiles\Sandboxie" -ErrorAction SilentlyContinue | % { $_.Name }) -join ' ')"; Get-Service Sbie* -ErrorAction SilentlyContinue | % { Say "dienst $($_.Name) $($_.Status)" }; & driverquery | Select-String -SimpleMatch 'Sbie' | % { Say "stuur: $_" }
if (Test-Path "$env:ProgramFiles\Sandboxie\Start.exe") { Start-Process "$env:ProgramFiles\Sandboxie\Start.exe" '/silent','/wait','cmd.exe','/c','echo hallo > C:\Users\Public\in-sandbox.txt' -Wait; Say "buiten de sandbox geschreven: $(Test-Path C:\Users\Public\in-sandbox.txt)"; Get-ChildItem C:\Sandbox -Recurse -Filter in-sandbox.txt -ErrorAction SilentlyContinue | % { Say "erin: $($_.FullName)" } }

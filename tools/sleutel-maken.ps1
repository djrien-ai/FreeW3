# Maakt eenmalig de sleutel waarmee nieuwe versies van FreeW3 ondertekend worden. Werkt met de gewone PowerShell van Windows.
# De privesleutel verschijnt niet op het scherm. Verlies hem niet: zonder kan FreeW3 zichzelf niet meer bijwerken.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Core
$maken = New-Object Security.Cryptography.CngKeyCreationParameters
$maken.ExportPolicy = [Security.Cryptography.CngExportPolicies]::AllowPlaintextExport
$cng = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256, $null, $maken)
$ec = New-Object Security.Cryptography.ECDsaCng $cng
$prive = [Convert]::ToBase64String($cng.Export([Security.Cryptography.CngKeyBlobFormat]::Pkcs8PrivateBlob))
$punt = $ec.ExportParameters($false).Q
$kop = [byte[]](0x30,0x59,0x30,0x13,0x06,0x07,0x2A,0x86,0x48,0xCE,0x3D,0x02,0x01,0x06,0x08,0x2A,0x86,0x48,0xCE,0x3D,0x03,0x01,0x07,0x03,0x42,0x00,0x04)
$publiek = [Convert]::ToBase64String([byte[]]($kop + $punt.X + $punt.Y))
if ($env:FREEW3_PROEF) { return @{ prive = $prive; publiek = $publiek } } # Voor de automatische test.

$kiezen = New-Object Windows.Forms.SaveFileDialog
$kiezen.Title = 'Save the private key, preferably on a USB stick'
$kiezen.FileName = 'FreeW3-signing-key.txt'
if ($kiezen.ShowDialog() -ne 'OK') { Write-Host 'Stopped. No key was saved.'; return }
[IO.File]::WriteAllText($kiezen.FileName, $prive)
[Windows.Forms.Clipboard]::SetText($prive)
Write-Host ''
Write-Host '1. The PRIVATE key is on your clipboard. Paste it only on the GitHub page that opens now:'
Write-Host '   Name:   UPDATE_SIGNING_KEY'
Write-Host '   Secret: paste with Ctrl+V, then Add secret'
Write-Host '   Never give it to anyone, not even in a chat.'
Start-Process 'https://github.com/enasnimai/FreeW3/settings/secrets/actions/new'
Read-Host 'Done? Press Enter'
[Windows.Forms.Clipboard]::SetText($publiek)
Write-Host ''
Write-Host '2. The PUBLIC key is now on your clipboard. Anyone may see it. Paste it in the chat:'
Write-Host "   $publiek"
Write-Host ''
Write-Host "3. Store the file $($kiezen.FileName) safely, not on this PC."
Read-Host 'Press Enter to close'

# Собирает моды, подписывает их и кладёт в update\ и dist\. Ничего не публикует.
# Пример: build.ps1 -Version 2.0.1 -Mods NecroCrossbows -Game 'D:\...\Necropolis'
param(
    [Parameter(Mandatory)][ValidatePattern('^\d{1,5}\.\d{1,5}\.\d{1,5}$')][string]$Version,
    [Parameter(Mandatory)][string]$Game,
    [ValidateSet('NecroStaffs','NecroCrossbows','NecroStamina','NecroFists','NecroDoors','NecroChemist','NecroWorld','NecroShields','NecroMerchant','NecroTargetLock','NecroOptimization','NecroParasites','NecroGestures')][string[]]$Mods = @('NecroStaffs','NecroCrossbows','NecroStamina','NecroFists','NecroDoors','NecroChemist','NecroWorld','NecroShields','NecroMerchant','NecroTargetLock','NecroOptimization','NecroParasites','NecroGestures'),
    [string]$Key,
    [string]$Out
)
$ErrorActionPreference = 'Stop'
if (-not $Out) { $Out = $PSScriptRoot }
if (-not $Key) { $Key = Join-Path $PSScriptRoot '..\StaffMod-key\private-key.xml' }
$m = Join-Path $Game 'Necropolis_Data\Managed'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs = @('mscorlib','System','System.Core','UnityEngine','UnityEngine.UI','Assembly-CSharp','Assembly-CSharp-firstpass','HBSNet' | ForEach-Object { "/r:$m\$_.dll" })
$update = Join-Path $Out 'update'; $dist = Join-Path $Out 'dist'; $temp = Join-Path $dist 'obj'
New-Item -ItemType Directory -Force $temp | Out-Null

# Библиотеки BepInEx берём из того же архива, который ставит установщик.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Get-ChildItem -LiteralPath "$PSScriptRoot\bepinex" -Filter 'BepInEx_win_x86_*.zip')[0].FullName)
foreach ($name in 'BepInEx.dll', '0Harmony.dll') {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry("BepInEx/core/$name"), "$temp\$name", $true)
    $refs += "/r:$temp\$name"
}
$zip.Dispose()

$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider
$rsa.PersistKeyInCsp = $false
$rsa.FromXmlString([IO.File]::ReadAllText($Key))
foreach ($mod in $Mods) {
    $dir = Join-Path $update $mod
    New-Item -ItemType Directory -Force $dir | Out-Null
    $info = "$temp\BuildInfo.cs"
    [IO.File]::WriteAllText($info, "namespace $mod { static class BuildInfo { public const string Version = `"$Version`"; } }")
    $src = @(Get-ChildItem -LiteralPath "$PSScriptRoot\src\Common", "$PSScriptRoot\src\$($mod.Substring(5))" -Filter *.cs | ForEach-Object { $_.FullName })
    & $csc /noconfig /nologo /nostdlib /target:library /optimize /codepage:65001 /langversion:5 @refs "/out:$temp\$mod.dll" $info @src
    if ($LASTEXITCODE) { exit 1 }

    $hash = (Get-FileHash -LiteralPath "$temp\$mod.dll" -Algorithm SHA256).Hash.ToLower()
    $sig = [Convert]::ToBase64String($rsa.SignData([Text.Encoding]::UTF8.GetBytes("$mod|$Version|$hash"), 'SHA1'))
    Get-ChildItem -LiteralPath $dir -Filter "$mod-*.dll" | Where-Object { $_.Name -ne "$mod-$Version.dll" } | Remove-Item
    Copy-Item "$temp\$mod.dll" "$dir\$mod-$Version.dll" -Force
    [IO.File]::WriteAllText("$dir\manifest.txt", "$Version`n$hash`n$sig`n")
    Write-Host "Собрано: $mod $Version"
}

# Архив для другого игрока: установщик, BepInEx и последние версии всех модов.
$pack = Join-Path $dist 'Necropolis FRE'
if (Test-Path -LiteralPath $pack) { Remove-Item -LiteralPath $pack -Recurse }
New-Item -ItemType Directory -Force "$pack\update" | Out-Null
foreach ($mod in 'NecroStaffs','NecroCrossbows','NecroStamina','NecroFists','NecroDoors','NecroChemist','NecroWorld','NecroShields','NecroMerchant','NecroTargetLock','NecroOptimization','NecroParasites','NecroGestures') {
    if (Test-Path -LiteralPath "$update\$mod") { Copy-Item -LiteralPath "$update\$mod" -Destination "$pack\update" -Recurse }
}
Copy-Item -LiteralPath "$PSScriptRoot\bepinex" -Destination $pack -Recurse
'install.ps1','install.cmd','uninstall.ps1','uninstall.cmd','README.txt' | ForEach-Object { Copy-Item "$PSScriptRoot\$_" $pack }
Compress-Archive -Path $pack -DestinationPath (Join-Path $dist "Necropolis FRE $Version.zip") -Force
Write-Host "Архив: dist\Necropolis FRE $Version.zip"

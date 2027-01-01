param([string]$Game, [string[]]$Mods)
$ErrorActionPreference = 'Stop'

function Find-Game {
    $roots = @()
    foreach ($k in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam') {
        $r = Get-ItemProperty -Path $k -ErrorAction SilentlyContinue
        if ($r.SteamPath) { $roots += $r.SteamPath }
        if ($r.InstallPath) { $roots += $r.InstallPath }
    }
    foreach ($root in @($roots)) {
        $vdf = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf) {
            foreach ($m in [regex]::Matches([IO.File]::ReadAllText($vdf), '"(?:path|\d+)"\s+"([^"]+[\\/][^"]*)"')) {
                $roots += $m.Groups[1].Value.Replace('\\', '\')
            }
        }
    }
    foreach ($root in $roots) {
        $g = [IO.Path]::Combine($root, 'steamapps\common\Necropolis')
        if (Test-Path -LiteralPath (Join-Path $g 'Necropolis_Data\Managed\Assembly-CSharp.dll')) { return [IO.Path]::GetFullPath($g) }
    }
}

if (-not $Game) { $Game = Find-Game }
if (-not $Game) { $Game = (Read-Host 'Игра не найдена. Вставь путь к папке Necropolis').Trim('" ') }
$managed = Join-Path $Game 'Necropolis_Data\Managed'
$dll     = Join-Path $managed 'Assembly-CSharp.dll'
if (-not (Test-Path -LiteralPath $dll)) { Write-Host "Это не папка Necropolis: $Game"; exit 1 }
Write-Host "Necropolis FRE"
Write-Host "Игра: $Game"

# Файлы запущенной игры менять нельзя.
$exe = Join-Path $Game 'Necropolis.exe'
if (Get-Process Necropolis -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    Write-Host 'Игра запущена. Закрой её, подожди несколько секунд и повтори.'; exit 2
}

# Прежний мод (до версии 2.0) был вписан прямо в Assembly-CSharp.dll.
function Remove-OldMod {
    $backup = "$dll.staffmod-backup"
    $isPatched = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($dll)).Contains('NecroStaffMod')
    if ($isPatched) {
        if (-not (Test-Path -LiteralPath $backup)) {
            Write-Host 'Стоит старый мод, а копии исходного файла нет. Проверь файлы игры в Steam, это вернёт оригинал, и повтори.'; exit 1
        }
        Move-Item -LiteralPath $backup -Destination $dll -Force
        Write-Host 'Старый мод удалён.'
    } elseif (Test-Path -LiteralPath $backup) {
        # Steam уже вернул свой файл: старую копию поверх него не кладём.
        Remove-Item -LiteralPath $backup
    }
    foreach ($f in 'NecroStaffMod.dll', 'StaffMod') {
        $p = Join-Path $managed $f
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse }
    }
}

$bep     = Join-Path $Game 'BepInEx'
$plugins = Join-Path $bep 'plugins'
$marker  = Join-Path $bep 'installed-by-necro-mods.txt'
$names   = [ordered]@{ NecroStaffs = 'Посохи'; NecroCrossbows = 'Арбалеты'; NecroStamina = 'Запас сил'; NecroFists = 'Кулаки'; NecroDoors = 'Двери'; NecroChemist = 'Химик'; NecroWorld = 'Медноголовый и окно проверки (F4)'; NecroShields = 'Щиты Нагуалей'; NecroMerchant = 'Торговец Старик'; NecroTargetLock = 'Захват цели'; NecroOptimization = 'Оптимизация'; NecroParasites = 'Паразиты'; NecroGestures = 'Жесты' }

# Проверяем всё нужное до первого изменения в игре.
$zip = Get-ChildItem -Path (Join-Path $PSScriptRoot 'bepinex\BepInEx_win_x86_*.zip') -ErrorAction SilentlyContinue | Select-Object -First 1
$files = @{}
foreach ($n in $names.Keys) {
    $manifest = Join-Path $PSScriptRoot "update\$n\manifest.txt"
    if (Test-Path -LiteralPath $manifest) {
        $lines = [IO.File]::ReadAllLines($manifest)
        $f = Join-Path $PSScriptRoot "update\$n\$n-$($lines[0].Trim()).dll"
        if ((Test-Path -LiteralPath $f) -and (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash -eq $lines[1].Trim()) { $files[$n] = $f }
    }
}
if (-not $zip -or $files.Count -ne $names.Count) {
    Write-Host 'Не хватает файлов. Распакуй архив целиком и запусти install.cmd из распакованной папки. Игра не изменена.'; exit 1
}

$Mods = @($Mods | Where-Object { $_ } | ForEach-Object { $_ -split "," })
if (-not $Mods) {
    Write-Host ''
    $i = 0; foreach ($n in $names.Keys) { $i++; Write-Host "  $i  $($names[$n])" }
    $answer = Read-Host 'Какие моды поставить? Enter - все, или номера, например 1 2'
    $picked = [regex]::Matches($answer, '\d+') | ForEach-Object { [int]$_.Value } | Where-Object { $_ -ge 1 -and $_ -le $names.Count }
    $Mods = @($names.Keys)
    if ($picked) { $Mods = @($picked | Sort-Object -Unique | ForEach-Object { @($names.Keys)[$_ - 1] }) }
}
foreach ($n in $Mods) { if (-not $files.ContainsKey($n)) { Write-Host "Нет такого мода: $n"; exit 1 } }

Remove-OldMod

# Если BepInEx уже стоит (например, для другого мода), его не трогаем.
if (-not ((Test-Path -LiteralPath (Join-Path $bep 'core\BepInEx.dll')) -and (Test-Path -LiteralPath (Join-Path $Game 'winhttp.dll')))) {
    $temp = Join-Path ([IO.Path]::GetTempPath()) ('necro-' + [Guid]::NewGuid().ToString('N'))
    Expand-Archive -LiteralPath $zip.FullName -DestinationPath $temp
    Get-ChildItem -LiteralPath $temp -Recurse -File | Unblock-File
    Get-ChildItem -LiteralPath $temp -Force | Copy-Item -Destination $Game -Recurse -Force
    Remove-Item -LiteralPath $temp -Recurse
    [IO.File]::WriteAllText($marker, 'BepInEx поставлен установщиком модов Necropolis, он же его и уберёт.')
    Write-Host 'BepInEx установлен.'
}

# Обычно BepInEx запускается так рано, что эта версия Unity падает от любого мода. Просим его начать чуть позже.
$cfg = Join-Path $bep 'config\BepInEx.cfg'
if (Test-Path -LiteralPath $cfg) {
    $text = [IO.File]::ReadAllText($cfg)
    $fixed = $text -replace '(?m)^Type = Application(?=\r?$)', 'Type = MonoBehaviour'
    if ($fixed -ne $text) { [IO.File]::WriteAllText($cfg, $fixed) }
} else {
    New-Item -ItemType Directory -Force (Split-Path $cfg) | Out-Null
    [IO.File]::WriteAllText($cfg, "[Preloader.Entrypoint]`r`nAssembly = UnityEngine.dll`r`nType = MonoBehaviour`r`nMethod = .cctor`r`n")
}

New-Item -ItemType Directory -Force $plugins | Out-Null
foreach ($n in $Mods) {
    $to = Join-Path $plugins "$n.dll"
    Copy-Item -LiteralPath $files[$n] -Destination $to -Force
    Unblock-File -LiteralPath $to
    Write-Host "Установлен мод: $($names[$n])"
}
Write-Host 'Готово. Запускай игру.'

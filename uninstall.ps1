param([string]$Game)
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

Remove-OldMod
foreach ($n in $names.Keys) {
    foreach ($f in "$n.dll", "$n.dll.old", "$n.dll.new") {
        $p = Join-Path $plugins $f
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p }
    }
}

# BepInEx убираем, только если его поставил наш установщик и им больше никто не пользуется.
$others = @('plugins', 'patchers' | ForEach-Object { Join-Path $bep $_ } | Where-Object { Test-Path -LiteralPath $_ } |
    ForEach-Object { Get-ChildItem -LiteralPath $_ -Recurse -File })
if ((Test-Path -LiteralPath $marker) -and $others.Count -eq 0) {
    Remove-Item -LiteralPath $bep -Recurse
    foreach ($f in 'winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'changelog.txt') {
        $p = Join-Path $Game $f
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p }
    }
    Write-Host 'Готово: моды и BepInEx удалены, игра в исходном виде.'
} else {
    Write-Host 'Готово: моды удалены. BepInEx оставлен.'
}

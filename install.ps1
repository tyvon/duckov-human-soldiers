# Duckov Human Soldiers. Installer for Windows (Steam).
#
#   irm https://raw.githubusercontent.com/tyvon/duckov-human-soldiers/main/install.ps1 | iex
#
# Remove the mod:
#   $env:DHS_UNINSTALL=1; irm https://raw.githubusercontent.com/tyvon/duckov-human-soldiers/main/install.ps1 | iex
#
# Game in an unusual place: set $env:DUCKOV_DIR to the game folder first.
# The script changes only the DuckovHumanSoldiers folder inside the game's Mods folder.

function Install-DuckovHumanSoldiers {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    $mod = 'DuckovHumanSoldiers'
    $appId = '3167020'
    $url = if ($env:DHS_URL) { $env:DHS_URL } else { 'https://github.com/tyvon/duckov-human-soldiers/releases/latest/download/DuckovHumanSoldiers.zip' }

    $game = $env:DUCKOV_DIR
    if (-not $game) {
        $steam = $null
        foreach ($key in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam') {
            $p = Get-ItemProperty -Path $key -ErrorAction SilentlyContinue
            if ($p.SteamPath) { $steam = $p.SteamPath; break }
            if ($p.InstallPath) { $steam = $p.InstallPath; break }
        }
        if (-not $steam) { throw 'Steam was not found. Set $env:DUCKOV_DIR to the game folder and try again.' }
        $libraries = @($steam)
        $vdf = Join-Path $steam 'steamapps/libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf) {
            $libraries += [regex]::Matches((Get-Content -Raw -LiteralPath $vdf), '"path"\s+"([^"]+)"') |
                ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' }
        }
        foreach ($lib in $libraries) {
            $manifest = Join-Path $lib "steamapps/appmanifest_$appId.acf"
            if (Test-Path -LiteralPath $manifest) {
                $dir = [regex]::Match((Get-Content -Raw -LiteralPath $manifest), '"installdir"\s+"([^"]+)"').Groups[1].Value
                $game = Join-Path $lib "steamapps/common/$dir"
                break
            }
        }
    }
    if (-not $game -or -not (Test-Path -LiteralPath (Join-Path $game 'Duckov_Data'))) {
        throw 'Escape from Duckov was not found. Set $env:DUCKOV_DIR to the game folder and try again.'
    }
    $mods = Join-Path $game 'Duckov_Data/Mods'
    $dest = Join-Path $mods $mod
    Write-Host "Game: $game"

    if ($env:DHS_UNINSTALL) {
        if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force; Write-Host 'Duckov Human Soldiers was removed. The ducks are back.' }
        else { Write-Host 'The mod is not installed here.' }
        return
    }

    $tmp = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString())
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        Write-Host 'Downloading the latest release...'
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $url -OutFile (Join-Path $tmp 'mod.zip') -UseBasicParsing
        Expand-Archive -LiteralPath (Join-Path $tmp 'mod.zip') -DestinationPath (Join-Path $tmp 'unpacked')
        $new = Join-Path $tmp "unpacked/$mod"
        if (-not (Test-Path -LiteralPath (Join-Path $new "$mod.dll")) -or -not (Test-Path -LiteralPath (Join-Path $new 'info.ini'))) { throw 'Unexpected archive contents.' }

        # Keep the player's settings: the old file is saved next to the new one.
        $old = Join-Path $dest 'config.ini'
        if (Test-Path -LiteralPath $old) {
            if ((Get-FileHash -LiteralPath $old).Hash -ne (Get-FileHash -LiteralPath (Join-Path $new 'config.ini')).Hash) {
                Copy-Item -LiteralPath $old -Destination (Join-Path $new 'config.old.ini')
                Write-Host 'Your previous settings are saved as config.old.ini.'
            }
        }
        New-Item -ItemType Directory -Path $mods -Force | Out-Null
        if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
        Copy-Item -LiteralPath $new -Destination $dest -Recurse
        Write-Host "Installed: $dest"
        Write-Host 'Start the game, open Mods in the main menu and turn on Duckov Human Soldiers.'
    }
    finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

Install-DuckovHumanSoldiers

# Installs Easy HKMP and the Hollow Knight Modding API (Windows, Steam).
# It backs up your saves first, and changes only the game's Managed folder.
param(
    # For testing: use this game folder, without looking at Steam
    [string] $GamePath,
    [string] $SavePath = (Join-Path $env:USERPROFILE 'AppData\LocalLow\Team Cherry\Hollow Knight'),
    [string] $BackupRoot = [Environment]::GetFolderPath('MyDocuments')
)

$ErrorActionPreference = 'Stop'
# The progress bar makes downloads in Windows PowerShell very slow
$ProgressPreference = 'SilentlyContinue'

$AppId = '367520'
# The versions of the game that the mod works with. The newest one is what Steam installs by itself.
$Versions = @(
    @{
        Game = '1.5.12620'
        Folder = 'HKMP-1.5.12620'
        ApiUrl = 'https://github.com/hk-modding/api/releases/download/1.5.12620-78/moddingapi.v78.windows.zip'
        ApiZipHash = '2215288BDFF23F2CD5DF4DF1AF81DA09238C67BEF4318EA61BC132523D19B4F0'
        ApiGameHash = '635F88F09EA9E9EB509E902D5362EE49BED4B4584191F1ADC357F42F2AD402F0'
    },
    @{
        Game = '1.5.78.11833'
        Folder = 'HKMP'
        ApiUrl = 'https://github.com/hk-modding/api/releases/download/1.5.78.11833-77/moddingapi.v77.windows.zip'
        ApiZipHash = 'BC9F0DB3D0916B05CD5A2420BB602FB1B239CE3FF6C289FD84BFFB682FB8F1D6'
        ApiGameHash = '5944411BD93830369390A4B51766EE68C4AB26195B299E25A07B5E7D0E00086D'
    }
)

function Get-Sha256([string] $Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }

function Write-Step([string] $Text) { Write-Host "`n> $Text" -ForegroundColor Cyan }

# Returns the Steam manifest of the game, or nothing
function Find-Manifest {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (-not $steam) { return }

    $libraries = @($steam)
    $list = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $list) {
        $libraries += [regex]::Matches((Get-Content -LiteralPath $list -Raw -Encoding UTF8), '"path"\s+"([^"]+)"') |
            ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' }
    }

    foreach ($library in $libraries) {
        $manifest = Join-Path $library "steamapps\appmanifest_$AppId.acf"
        if (Test-Path -LiteralPath $manifest) { return $manifest }
    }
}

# Whether Steam is done with installing or updating the game
function Test-SteamReady([string] $Manifest) {
    return -not $Manifest -or (Get-Content -LiteralPath $Manifest -Raw -Encoding UTF8) -match '"StateFlags"\s+"4"'
}

# Returns the entry of $Versions for the installed game, or nothing if the mod does not work with it. The game's main file
# contains its version as text, with or without the Modding API.
function Find-Version([string] $GameDll) {
    try { $bytes = [IO.File]::ReadAllBytes($GameDll) } catch { return }

    # One character per byte, so that the text is found at any position
    $text = [Text.Encoding]::GetEncoding(28591).GetString($bytes)
    foreach ($version in $Versions) {
        # Preceded by its length, so that a longer version with the same start does not count
        $stored = [char] ($version.Game.Length * 2 + 1) + (($version.Game.ToCharArray() | ForEach-Object { "$_`0" }) -join '')
        if ($text.IndexOf($stored, [StringComparison]::Ordinal) -ge 0) { return $version }
    }
}

function Install-Everything {
    Write-Host 'Easy HKMP installer' -ForegroundColor Green

    foreach ($entry in $Versions) {
        if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot "$($entry.Folder)\HKMP.dll"))) {
            throw 'The mod files are missing. Extract the whole zip, then run Install again.'
        }
    }

    Write-Step 'Looking for Hollow Knight'
    if (-not $GamePath) {
        $manifest = Find-Manifest
        if (-not $manifest) { throw 'Could not find the Steam version of Hollow Knight on this PC.' }

        $folder = [regex]::Match((Get-Content -LiteralPath $manifest -Raw -Encoding UTF8), '"installdir"\s+"([^"]+)"').Groups[1].Value
        $script:GamePath = Join-Path (Split-Path $manifest) "common\$folder"
    }
    Write-Host "Found: $GamePath"

    $managed = Join-Path $GamePath 'hollow_knight_Data\Managed'
    $gameDll = Join-Path $managed 'Assembly-CSharp.dll'

    if (-not (Test-SteamReady $manifest)) {
        Write-Step 'Steam is updating Hollow Knight. This window then continues by itself.'
        while (-not (Test-SteamReady $manifest)) { Start-Sleep -Seconds 2 }
    }

    if (-not (Test-Path -LiteralPath $gameDll)) { throw "This does not look like the Hollow Knight folder: $GamePath" }

    $version = Find-Version $gameDll
    if (-not $version) {
        $oldest = $Versions[-1].Game
        if (-not $manifest) { throw "The mod needs Hollow Knight $(($Versions | ForEach-Object { $_.Game }) -join ' or ')." }

        Write-Step 'The mod does not work with this version of Hollow Knight yet'
        Write-Host 'Steam now opens the settings of Hollow Knight. There:'
        Write-Host '  1. Click "Game Versions & Betas" (or "Betas").'
        Write-Host "  2. Choose $oldest."
        Write-Host '  3. Wait until Steam has downloaded it. This window then continues by itself.'
        Start-Process "steam://gameproperties/$AppId"
        while (-not $version) {
            Start-Sleep -Seconds 2
            if (Test-SteamReady $manifest) { $version = Find-Version $gameDll }
        }
    }
    Write-Host "Version: $($version.Game)"
    $source = Join-Path $PSScriptRoot $version.Folder

    $exe = Join-Path $GamePath 'hollow_knight.exe'
    $isRunning = { Get-Process hollow_knight -ErrorAction SilentlyContinue | Where-Object { -not $_.Path -or $_.Path -eq $exe } }
    if (& $isRunning) {
        Write-Step 'Please close Hollow Knight. This window then continues by itself.'
        while (& $isRunning) { Start-Sleep -Seconds 1 }
    }

    $backup = Join-Path $BackupRoot ('Hollow Knight Backup ' + (Get-Date -Format 'yyyy-MM-dd HH.mm.ss'))
    if (Test-Path -LiteralPath $SavePath) {
        Write-Step 'Backing up your saves'
        New-Item -ItemType Directory -Path $backup -Force | Out-Null
        Copy-Item -LiteralPath $SavePath -Destination (Join-Path $backup 'Saves') -Recurse
        Write-Host "Saved in: $backup"
    }

    Write-Step 'Installing the Modding API'
    if ((Get-Sha256 $gameDll) -eq $version.ApiGameHash) {
        Write-Host 'Already installed.'
    } else {
        $temp = Join-Path ([IO.Path]::GetTempPath()) ('EasyHKMP-' + [guid]::NewGuid())
        New-Item -ItemType Directory -Path $temp | Out-Null
        try {
            $zip = Join-Path $temp 'api.zip'
            Write-Host 'Downloading from github.com/hk-modding/api ...'
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -Uri $version.ApiUrl -OutFile $zip -UseBasicParsing
            if ((Get-Sha256 $zip) -ne $version.ApiZipHash) { throw 'The download of the Modding API is damaged. Try again.' }

            $files = Join-Path $temp 'files'
            Expand-Archive -LiteralPath $zip -DestinationPath $files
            # The game's main file goes last: it is how the check above knows that everything was copied
            Get-ChildItem -LiteralPath $files -File | Where-Object { $_.Extension -in '.dll', '.xml' } |
                Sort-Object { $_.Name -eq 'Assembly-CSharp.dll' } |
                ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $managed -Force }
        } finally {
            Remove-Item -LiteralPath $temp -Recurse -Force
        }
        Write-Host 'Done.'
    }

    Write-Step 'Installing the mod'
    $target = Join-Path $managed 'Mods\HKMP'
    $oldDll = Join-Path $target 'HKMP.dll'
    if ((Test-Path -LiteralPath $oldDll) -and (Get-Sha256 $oldDll) -ne (Get-Sha256 (Join-Path $source 'HKMP.dll'))) {
        $oldCopy = Join-Path $backup 'Old HKMP'
        New-Item -ItemType Directory -Path $oldCopy -Force | Out-Null
        # Only what the old version needs to run. Documents is often synced online, so the private key, the certificate and the
        # player lists stay in the mod folder, where the new version keeps using them
        Get-ChildItem -LiteralPath $target -File | Where-Object { $_.Extension -in '.dll', '.pdb', '.xml', '.txt', '.md' } |
            Copy-Item -Destination $oldCopy
        Write-Host "Kept a copy of your old HKMP in: $oldCopy"
    }
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    Get-ChildItem -LiteralPath $source -File | Copy-Item -Destination $target -Force

    foreach ($file in Get-ChildItem -LiteralPath $source -File) {
        if ((Get-Sha256 $file.FullName) -ne (Get-Sha256 (Join-Path $target $file.Name))) { throw "$($file.Name) was not copied correctly." }
    }

    Write-Host "`nDone! Start Hollow Knight from Steam and choose Start Multiplayer." -ForegroundColor Green
}

try {
    Install-Everything
} catch [UnauthorizedAccessException] {
    Write-Host "`nWindows did not allow changing the game folder." -ForegroundColor Red
    Write-Host 'Right-click Install.bat, choose "Run as administrator" and try again.'
    exit 1
} catch {
    Write-Host "`nNot installed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

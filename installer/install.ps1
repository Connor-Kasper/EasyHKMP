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
$GameVersion = '1.5.78.11833'
$ApiUrl = 'https://github.com/hk-modding/api/releases/download/1.5.78.11833-77/moddingapi.v77.windows.zip'
$ApiZipHash = 'BC9F0DB3D0916B05CD5A2420BB602FB1B239CE3FF6C289FD84BFFB682FB8F1D6'
$ApiGameHash = '5944411BD93830369390A4B51766EE68C4AB26195B299E25A07B5E7D0E00086D'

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

# Whether Steam has finished installing the version that the mod needs
function Test-GameVersion([string] $Manifest) {
    $text = Get-Content -LiteralPath $Manifest -Raw -Encoding UTF8
    $mounted = [regex]::Match($text, '"MountedConfig"\s*\{[^}]*"BetaKey"\s+"([^"]*)"').Groups[1].Value
    return $mounted -eq $GameVersion -and $text -match '"StateFlags"\s+"4"'
}

function Install-Everything {
    Write-Host 'Easy HKMP installer' -ForegroundColor Green

    $source = Join-Path $PSScriptRoot 'HKMP'
    if (-not (Test-Path -LiteralPath (Join-Path $source 'HKMP.dll'))) {
        throw 'The mod files are missing. Extract the whole zip, then run Install again.'
    }

    Write-Step 'Looking for Hollow Knight'
    if (-not $GamePath) {
        $manifest = Find-Manifest
        if (-not $manifest) { throw 'Could not find the Steam version of Hollow Knight on this PC.' }

        $folder = [regex]::Match((Get-Content -LiteralPath $manifest -Raw -Encoding UTF8), '"installdir"\s+"([^"]+)"').Groups[1].Value
        $script:GamePath = Join-Path (Split-Path $manifest) "common\$folder"
    }
    Write-Host "Found: $GamePath"

    if ($manifest -and -not (Test-GameVersion $manifest)) {
        Write-Step "Hollow Knight has to be version $GameVersion"
        Write-Host 'Steam now opens the settings of Hollow Knight. There:'
        Write-Host '  1. Click "Game Versions & Betas" (or "Betas").'
        Write-Host "  2. Choose $GameVersion."
        Write-Host '  3. Wait until Steam has downloaded it. This window then continues by itself.'
        Start-Process "steam://gameproperties/$AppId"
        while (-not (Test-GameVersion $manifest)) { Start-Sleep -Seconds 2 }
        Write-Host 'The version is right.'
    }

    $managed = Join-Path $GamePath 'hollow_knight_Data\Managed'
    $gameDll = Join-Path $managed 'Assembly-CSharp.dll'
    if (-not (Test-Path -LiteralPath $gameDll)) { throw "This does not look like the Hollow Knight folder: $GamePath" }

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
    if ((Get-Sha256 $gameDll) -eq $ApiGameHash) {
        Write-Host 'Already installed.'
    } else {
        $temp = Join-Path ([IO.Path]::GetTempPath()) ('EasyHKMP-' + [guid]::NewGuid())
        New-Item -ItemType Directory -Path $temp | Out-Null
        try {
            $zip = Join-Path $temp 'api.zip'
            Write-Host 'Downloading from github.com/hk-modding/api ...'
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -Uri $ApiUrl -OutFile $zip -UseBasicParsing
            if ((Get-Sha256 $zip) -ne $ApiZipHash) { throw 'The download of the Modding API is damaged. Try again.' }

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

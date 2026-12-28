# Installs Easy HKMP and the Hollow Knight Modding API (Windows, game from Steam or the Microsoft Store).
# If it does not find the game, it asks for the folder.
# It copies your saves to Documents first. Then it changes the game's Managed folder, and if you use Lumafly, the entry of
# HKMP in its list.
param(
    # For testing: use this game folder, without looking for one
    [string] $GamePath,
    # Where Steam is, or nothing if this PC does not have it
    [string] $SteamPath = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath,
    # Where to look for the game from the Microsoft Store or the Xbox app, and for its saves
    [string[]] $StoreDrives = @([IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -eq 'Fixed' -and $_.IsReady } |
        ForEach-Object { $_.RootDirectory.FullName }),
    [string] $StoreSavePath = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Packages\TeamCherry*\SystemAppData\wgs'),
    [string] $SavePath = (Join-Path $env:USERPROFILE 'AppData\LocalLow\Team Cherry\Hollow Knight'),
    [string] $BackupRoot = [Environment]::GetFolderPath('MyDocuments'),
    # Where Lumafly keeps its settings and its list of installed mods
    [string] $LumaflyPath = (Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'HKModInstaller')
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
    if (-not $SteamPath) { return }

    $libraries = @($SteamPath)
    $list = Join-Path $SteamPath 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $list) {
        $libraries += [regex]::Matches((Get-Content -LiteralPath $list -Raw -Encoding UTF8), '"path"\s+"([^"]+)"') |
            ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' }
    }

    foreach ($library in $libraries) {
        # Steam remembers folders on drives that are gone, and Join-Path fails with those
        if (-not (Test-Path -LiteralPath $library)) { continue }
        $manifest = Join-Path $library "steamapps\appmanifest_$AppId.acf"
        if (Test-Path -LiteralPath $manifest) { return $manifest }
    }
}

# Returns the folder in the game folder that has the files of the game in it, or nothing if it is another game
function Find-DataFolder([string] $Path) {
    foreach ($folder in Get-ChildItem -LiteralPath $Path -Directory -Filter '*_Data' -ErrorAction SilentlyContinue) {
        if (-not (Test-Path -LiteralPath (Join-Path $folder.FullName 'Managed\Assembly-CSharp.dll'))) { continue }
        if ($folder.Name -in 'hollow_knight_Data', 'Hollow Knight_Data') { return $folder.FullName }

        # The developer and the name of the game
        $info = Join-Path $folder.FullName 'app.info'
        if ((Test-Path -LiteralPath $info) -and @(Get-Content -LiteralPath $info)[1] -eq 'Hollow Knight') { return $folder.FullName }
    }
}

# Returns the game folders of the Microsoft Store version. The Xbox app has a folder with games on each drive.
function Find-StoreGames {
    foreach ($drive in $StoreDrives) {
        if (-not (Test-Path -LiteralPath $drive)) { continue }
        $names = @('XboxGames')
        $file = Join-Path $drive '.GamingRoot'
        if (Test-Path -LiteralPath $file) {
            # The player can choose another folder. Its name comes after 8 other bytes
            try { $names += [Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes($file)).Substring(4).Split([char] 0) } catch { }
        }

        foreach ($name in $names | Where-Object { $_ } | Select-Object -Unique) {
            foreach ($game in Get-ChildItem -LiteralPath (Join-Path $drive $name) -Directory -ErrorAction SilentlyContinue) {
                $content = Join-Path $game.FullName 'Content'
                if (Find-DataFolder $content) { $content }
            }
        }
    }
}

# Returns the game folder for what the player chose: that folder, one above it, the game's exe or a folder inside the game.
# Returns more than one if the folder has several copies of the game in it, and nothing if there is none
function Resolve-GameFolder([string] $Path) {
    # "Copy as path" in Windows puts quotes around it
    $Path = $Path.Trim().Trim('"', "'").Trim()
    if (-not $Path) { return }
    try {
        if ([IO.File]::Exists($Path)) { $Path = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Path)) }
        if (-not [IO.Directory]::Exists($Path)) { return }
        $folder = [IO.DirectoryInfo] [IO.Path]::GetFullPath($Path)
    } catch { return }

    for ($up = $folder; $up; $up = $up.Parent) {
        if (Find-DataFolder $up.FullName) { return $up.FullName.TrimEnd('\') }
    }
    # Also if it is a folder where Steam keeps games
    $above = '', 'common', 'steamapps\common' | ForEach-Object { Join-Path $folder.FullName $_ }
    foreach ($inside in Get-ChildItem -LiteralPath $above -Directory -ErrorAction SilentlyContinue) {
        # The Xbox app puts the game in a folder called Content
        foreach ($game in $inside.FullName, (Join-Path $inside.FullName 'Content')) {
            if (Find-DataFolder $game) { $game }
        }
    }
}

# Opens a window of Windows to choose a folder. Returns nothing if the player closes it or if it can't open
function Show-FolderWindow {
    try {
        Add-Type -AssemblyName System.Windows.Forms
        $dialog = New-Object Windows.Forms.FolderBrowserDialog
        $dialog.Description = 'Choose the folder of Hollow Knight. It has hollow_knight.exe in it.'
        $dialog.ShowNewFolderButton = $false
        # Without this, the window can open behind the others
        $owner = New-Object Windows.Forms.Form -Property @{ TopMost = $true }
        try {
            if ($dialog.ShowDialog($owner) -eq 'OK') { return $dialog.SelectedPath }
        } finally {
            $owner.Dispose()
            $dialog.Dispose()
        }
    } catch { }
}

# Lets the player choose the game folder until it is the right one. Returns nothing if the player stops
function Select-GameFolder {
    Write-Host 'If you have the game, choose its folder in the window that opens now.'
    Write-Host 'To find it in Steam: right-click Hollow Knight, then Manage > Browse local files.'
    Write-Host "If you don't have it on this PC yet, install it with Steam or the Xbox app first."
    while ($true) {
        $path = Show-FolderWindow
        if (-not $path) { $path = Read-Host "`nYou can also paste the path of the folder here. Or just press Enter to stop" }
        if (-not "$path".Trim()) { return }

        $found = @(Resolve-GameFolder $path)
        if ($found.Count -eq 1) { return $found[0] }
        if ($found) {
            Write-Host "`nThere is more than one Hollow Knight in ${path}. Choose the folder of the one you play." -ForegroundColor Yellow
        } else {
            Write-Host "`nHollow Knight is not in this folder: $path" -ForegroundColor Yellow
            Write-Host 'The right one has hollow_knight.exe and the folder hollow_knight_Data in it. Try again.'
        }
    }
}

# Returns the Steam manifest that belongs to a game folder, or nothing if the game is not in a folder of Steam
function Find-ManifestOf([string] $Path) {
    $common = Split-Path $Path
    if (-not $common -or (Split-Path $common -Leaf) -ne 'common') { return }
    $manifest = Join-Path (Split-Path $common) "appmanifest_$AppId.acf"
    if ((Test-Path -LiteralPath $manifest) -and (Get-InstallFolder $manifest) -eq $Path) { return $manifest }
}

# Returns the game folder that a Steam manifest belongs to
function Get-InstallFolder([string] $Manifest) {
    $folder = [regex]::Match((Get-Content -LiteralPath $Manifest -Raw -Encoding UTF8), '"installdir"\s+"([^"]+)"').Groups[1].Value
    return Join-Path (Split-Path $Manifest) "common\$folder"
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

function Get-NormalPath([string] $Path) { [IO.Path]::GetFullPath(($Path -replace '/', '\')).TrimEnd('\') }

function Get-AssemblyName([string] $Path) { try { [Reflection.AssemblyName]::GetAssemblyName($Path).Name } catch { } }

# Moves other copies of HKMP in the Mods folder, such as the regular HKMP in a folder of its own, to Mods\Disabled. With two
# copies, the Modding API starts neither of them. It only loads the files directly in each folder, and nothing in Disabled.
function Move-OtherHkmp([string] $Mods) {
    $disabled = Join-Path $Mods 'Disabled'
    foreach ($folder in Get-ChildItem -LiteralPath $Mods -Directory | Where-Object { $_.Name -notin 'HKMP', 'Disabled' }) {
        $dlls = @(Get-ChildItem -LiteralPath $folder.FullName -Filter '*.dll' -File)
        $copies = @($dlls | Where-Object { (Get-AssemblyName $_.FullName) -eq 'HKMP' })
        if (-not $copies) { continue }

        $onlyHkmp = @($dlls | Where-Object { $_ -notin $copies -and $_.Name -notlike 'BouncyCastle*' }).Count -eq 0
        # A copy taken out of another mod's folder gets a name of its own, so Lumafly doesn't take it for that mod
        $name = if ($onlyHkmp) { $folder.Name } else { "HKMP (from $($folder.Name))" }
        $target = Join-Path $disabled $name
        for ($i = 2; Test-Path -LiteralPath $target; $i++) { $target = Join-Path $disabled "$name ($i)" }
        New-Item -ItemType Directory -Path $disabled -Force | Out-Null
        if ($onlyHkmp) {
            # A folder with only HKMP in it
            Move-Item -LiteralPath $folder.FullName -Destination $target
        } else {
            # A folder of another mod that also contains HKMP: only HKMP is moved
            New-Item -ItemType Directory -Path $target | Out-Null
            $copies | Move-Item -Destination $target
        }
        Write-Host "Moved another copy of HKMP from Mods\$($folder.Name) to $(Join-Path 'Mods\Disabled' (Split-Path $target -Leaf))"
    }
}

# Lumafly replaces the mods it installed from its list with their newest version when "Update all" is clicked or an add-on is
# installed. If it has HKMP written down as one of those, it is written down as another version of HKMP instead: Lumafly's own
# way of keeping such a version, which it then only replaces when the player clicks Update, Reset or Reinstall on HKMP.
function Register-WithLumafly([string] $Managed, [string] $Backup) {
    $list = Join-Path $LumaflyPath 'InstalledMods.json'
    $settings = Join-Path $LumaflyPath 'HKInstallerSettings.json'
    $read = { param($Path) Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json }
    $needed = {
        if (-not (Test-Path -LiteralPath $list) -or -not (Test-Path -LiteralPath $settings)) { return $false }
        $folder = (& $read $settings).ManagedFolder
        if (-not $folder -or (Get-NormalPath $folder) -ne (Get-NormalPath $Managed)) { return $false }
        return $null -ne (& $read $list).Mods.HKMP
    }

    try {
        if (-not (& $needed)) { return }
        $isOpen = { Get-Process Lumafly -ErrorAction SilentlyContinue }
        if (& $isOpen) {
            Write-Step 'Please close Lumafly. This window then continues by itself.'
            while (& $isOpen) { Start-Sleep -Seconds 1 }
            # Lumafly saves its list when it closes
            Start-Sleep -Seconds 2
            if (-not (& $needed)) { return }
        }

        Write-Step 'Telling Lumafly to keep Easy HKMP'
        $mods = & $read $list
        New-Item -ItemType Directory -Path $Backup -Force | Out-Null
        Copy-Item -LiteralPath $list -Destination (Join-Path $Backup 'Lumafly InstalledMods.json')

        $pinned = [bool] $mods.Mods.HKMP.Pinned
        $mods.Mods.PSObject.Properties.Remove('HKMP')
        if ($null -eq $mods.NotInModlinksMods) {
            $mods | Add-Member -NotePropertyName NotInModlinksMods -NotePropertyValue ([pscustomobject] @{}) -Force
        }
        $entry = [pscustomobject] [ordered] @{ Installed = $true; ModlinksMod = $true; Enabled = $true; Pinned = $pinned }
        $mods.NotInModlinksMods | Add-Member -NotePropertyName HKMP -NotePropertyValue $entry -Force

        [IO.File]::WriteAllText("$list.new", ($mods | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
        Move-Item -LiteralPath "$list.new" -Destination $list -Force
        Write-Host 'Done. Lumafly now lists HKMP as a custom version and leaves it alone when updating other mods.'
        Write-Host "Its old list is in: $Backup"
    } catch {
        Write-Host "Could not read or change Lumafly's list of mods. If you use Lumafly, don't click Update on HKMP there."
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
    $isStore = $false
    $isChosen = $false
    if (-not $GamePath) {
        $manifest = Find-Manifest
        $storeGames = @(Find-StoreGames)
        $isStore = -not $manifest -and $storeGames
        if ($manifest -and $storeGames) {
            Write-Host 'You have Hollow Knight from Steam and from the Microsoft Store.'
            do { $answer = Read-Host 'Type 1 for Steam or 2 for the Microsoft Store and press Enter' } until ($answer -in '1', '2')
            $isStore = $answer -eq '2'
        }

        if ($isStore) {
            $manifest = $null
            $script:GamePath = $storeGames[0]
        } elseif ($manifest) {
            $script:GamePath = Get-InstallFolder $manifest
        }

        # Steam can also still list a game whose folder was moved or deleted
        if (-not $GamePath -or ($manifest -and (Test-SteamReady $manifest) -and -not (Find-DataFolder $GamePath))) {
            Write-Step 'I could not find Hollow Knight by myself'
            $script:GamePath = Select-GameFolder
            if (-not $GamePath) {
                Write-Host "`nStopped. Nothing was installed or changed."
                exit 1
            }
            $isChosen = $true
            $manifest = Find-ManifestOf $GamePath
            $isStore = (Split-Path $GamePath -Leaf) -eq 'Content'
        }
    }
    Write-Host "Found: $GamePath"

    $data = Find-DataFolder $GamePath
    if (-not $data) { $data = Join-Path $GamePath 'hollow_knight_Data' }
    $managed = Join-Path $data 'Managed'
    $gameDll = Join-Path $managed 'Assembly-CSharp.dll'

    if (-not (Test-SteamReady $manifest)) {
        Write-Step 'Steam is updating Hollow Knight. This window then continues by itself.'
        $waited = 0
        while (-not (Test-SteamReady $manifest)) {
            Start-Sleep -Seconds 2
            $waited += 2

            # Steam can plan an update for later, and then nothing happens until somebody starts it
            if ($waited -eq 20) {
                Write-Host 'Nothing happens? Open Steam > Downloads and start the update of Hollow Knight there.' -ForegroundColor Yellow
            }
        }
    }

    if (-not (Test-Path -LiteralPath $gameDll)) { throw "This does not look like the Hollow Knight folder: $GamePath" }

    $version = Find-Version $gameDll
    if (-not $version) {
        $oldest = $Versions[-1].Game
        if (-not $manifest) {
            $hint = if ($isStore) { ' Look for an update of the game in the Xbox app.' }
            throw "The mod needs Hollow Knight $(($Versions | ForEach-Object { $_.Game }) -join ' or ').$hint"
        }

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

    $exeName = (Split-Path $data -Leaf) -replace '_Data$', ''
    $exe = Join-Path $GamePath "$exeName.exe"
    $isRunning = { Get-Process $exeName -ErrorAction SilentlyContinue | Where-Object { -not $_.Path -or $_.Path -eq $exe } }
    if (& $isRunning) {
        Write-Step 'Please close Hollow Knight. This window then continues by itself.'
        while (& $isRunning) { Start-Sleep -Seconds 1 }
    }

    $hasSaves = Test-Path -LiteralPath $SavePath
    if ($hasSaves) { Write-Step 'Backing up your saves' }
    $backupName = 'Hollow Knight Backup ' + (Get-Date -Format 'yyyy-MM-dd HH.mm.ss')
    # Windows can keep programs from writing to Documents, for example with its protection against ransomware. Then the copy
    # goes next to it, into the user's own folder
    $backup = $null
    foreach ($root in @($BackupRoot, $env:USERPROFILE) | Where-Object { $_ } | Select-Object -Unique) {
        $folder = Join-Path $root $backupName
        try {
            New-Item -ItemType Directory -Path $folder -Force | Out-Null
            $test = Join-Path $folder 'test.txt'
            [IO.File]::WriteAllText($test, 'test')
            Remove-Item -LiteralPath $test
            if ($hasSaves) { Copy-Item -LiteralPath $SavePath -Destination (Join-Path $folder 'Saves') -Recurse }
            $backup = $folder
            break
        } catch {
            $backupError = $_.Exception.Message
            Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    if (-not $backup) { throw "Could not copy your saves, so nothing was changed. $backupError" }
    # Without saves the folder is only made again if something else has to be kept
    if ($hasSaves) { Write-Host "Saved in: $backup" } else { Remove-Item -LiteralPath $backup }

    if ($isStore -and (Test-Path -Path $StoreSavePath)) {
        Write-Step 'Backing up your saves of the Microsoft Store version'
        New-Item -ItemType Directory -Path $backup -Force | Out-Null
        # Silksong has a folder like that too. The names are short, because Windows does not allow paths over 260 characters
        # and those in there are already long
        $number = 0
        foreach ($folder in Get-Item -Path $StoreSavePath) {
            $number++
            Copy-Item -LiteralPath $folder.FullName -Destination (Join-Path $backup "Store $number") -Recurse
            Add-Content -LiteralPath (Join-Path $backup 'Store.txt') -Value "Store $number is from $($folder.FullName)" -Encoding UTF8
        }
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

    Move-OtherHkmp (Join-Path $managed 'Mods')
    Register-WithLumafly $managed $backup

    $from = if ($isStore) { ' from the Xbox app' } elseif ($manifest -or -not $isChosen) { ' from Steam' }
    Write-Host "`nDone! Start Hollow Knight$from and choose Start Multiplayer." -ForegroundColor Green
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

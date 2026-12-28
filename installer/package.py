"""Builds the mod for both versions of the game and makes EasyHKMP.zip and EasyHKMP-manual.zip, for copying the files by hand.

python installer/package.py REFERENCES_1.5.78 REFERENCES_1.5.12620, each a folder with the files of the game's Managed folder
"""
import pathlib
import subprocess
import sys
import time
import zipfile

root = pathlib.Path(__file__).resolve().parent.parent
if len(sys.argv) != 3:
    sys.exit(__doc__)

# The folder of 1.5.78 keeps its name, because the updater of 3.0.0-easy2 looks for it
builds = {"HKMP": ("1.5.78", sys.argv[1]), "HKMP-1.5.12620": ("1.5.12620", sys.argv[2])}
files = {
    "Install.bat": root / "installer" / "Install.bat",
    "README.txt": root / "installer" / "README.txt",
    "files/install.ps1": root / "installer" / "install.ps1",
    "install-linux.sh": root / "installer" / "install-linux.sh",
    "install-mac.sh": root / "installer" / "install-mac.sh",
    "EasyHKMP-Linux.desktop": root / "installer" / "EasyHKMP-Linux.desktop",
}
# What the folders are called in the zip for copying by hand
manual_folders = {"HKMP": "Hollow Knight 1.5.78.11833", "HKMP-1.5.12620": "Hollow Knight 1.5.12620"}
manual = {"README.txt": root / "installer" / "README-manual.txt"}
# Those are also uploaded next to the zip. Linux and Mac need LF line ends and the permission to run them
linux = {name: path for name, path in files.items() if path.suffix in (".sh", ".desktop")}
for path in linux.values():
    if b"\r" in path.read_bytes():
        sys.exit(f"Not packaged: {path} has the line ends of Windows. Check it out again with Git (see .gitattributes).")

for folder, (version, references) in builds.items():
    references = pathlib.Path(references).resolve()
    if (references / "TeamCherry.TK2D.dll").exists() != (version == "1.5.12620"):
        sys.exit(f"Not packaged: {references} is not from version {version}.")

    build = root / "HKMP" / "bin" / version
    # So that an older build is never packaged
    (build / "HKMP.dll").unlink(missing_ok=True)
    result = subprocess.run([
        "dotnet", "build", root / "HKMP" / "HKMP.csproj", "-c", "Release", "-v", "q", "-nologo", "--no-incremental",
        f"-p:References={references}", f"-p:OutputDirectory={build}"
    ])
    if result.returncode != 0:
        sys.exit(f"Not packaged: the build for {version} failed.")

    # Never more than these: the Modding API and the files of the game are not ours to pass on
    mod = {
        "HKMP.dll": build / "HKMP.dll",
        "BouncyCastle.Cryptography.dll": build / "BouncyCastle.Cryptography.dll",
        "LICENSE.txt": root / "LICENSE",
        "FORK_CHANGES.md": root / "FORK_CHANGES.md",
        "BouncyCastle-LICENSE.md": root / "installer" / "BouncyCastle-LICENSE.md",
    }
    files |= {f"files/{folder}/{name}": path for name, path in mod.items()}
    manual |= {f"{manual_folders[folder]}/Mods/HKMP/{name}": path for name, path in mod.items()}

for path in (files | manual).values():
    if not path.exists():
        sys.exit(f"Not packaged: {path} is missing.")
with zipfile.ZipFile(root / "installer" / "EasyHKMP.zip", "w", zipfile.ZIP_DEFLATED) as package:
    for name, path in files.items():
        if name not in linux:
            package.write(path, name)
            continue

        script = zipfile.ZipInfo(name, date_time=time.localtime(path.stat().st_mtime)[:6])
        script.create_system = 3
        script.external_attr = 0o100755 << 16
        script.compress_type = zipfile.ZIP_DEFLATED
        package.writestr(script, path.read_bytes())
with zipfile.ZipFile(root / "installer" / "EasyHKMP-manual.zip", "w", zipfile.ZIP_DEFLATED) as package:
    for name, path in manual.items():
        package.write(path, name)

"""Makes EasyHKMP.zip from a Release build: python installer/package.py"""
import pathlib
import sys
import zipfile

root = pathlib.Path(__file__).resolve().parent.parent
build = root / "HKMP" / "bin" / "Release" / "net472"
files = {
    "Install.bat": root / "installer" / "Install.bat",
    "README.txt": root / "installer" / "README.txt",
    "files/install.ps1": root / "installer" / "install.ps1",
    "files/HKMP/HKMP.dll": build / "HKMP.dll",
    "files/HKMP/BouncyCastle.Cryptography.dll": build / "BouncyCastle.Cryptography.dll",
    "files/HKMP/LICENSE.txt": root / "LICENSE",
    "files/HKMP/FORK_CHANGES.md": root / "FORK_CHANGES.md",
    "files/HKMP/BouncyCastle-LICENSE.md": root / "installer" / "BouncyCastle-LICENSE.md",
}

# BouncyCastle comes from NuGet with its own date, so only the date of the mod itself says something
sources = [
    path for path in (root / "HKMP").rglob("*")
    if path.suffix in (".cs", ".csproj", ".props", ".json", ".png", ".dat")
    and not {"bin", "obj"} & set(path.relative_to(root).parts)
]
newest = max(sources, key=lambda path: path.stat().st_mtime)
dll = files["files/HKMP/HKMP.dll"]

for path in files.values():
    if not path.exists():
        sys.exit(f"Not packaged: {path} is missing. Make a Release build first.")
if dll.stat().st_mtime < newest.stat().st_mtime:
    sys.exit(f"Not packaged: HKMP.dll is older than {newest.relative_to(root)}. Make a Release build first.")

with zipfile.ZipFile(root / "installer" / "EasyHKMP.zip", "w", zipfile.ZIP_DEFLATED) as package:
    for name, path in files.items():
        package.write(path, name)

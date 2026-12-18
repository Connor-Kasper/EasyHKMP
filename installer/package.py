"""Makes EasyHKMP.zip from a Release build: python installer/package.py"""
import pathlib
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

with zipfile.ZipFile(root / "installer" / "EasyHKMP.zip", "w", zipfile.ZIP_DEFLATED) as package:
    for name, path in files.items():
        package.write(path, name)

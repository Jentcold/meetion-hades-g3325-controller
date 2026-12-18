# PyInstaller spec: one-file, windowed HadesControl.exe.  Build:  pyinstaller packaging/hades.spec
from pathlib import Path

ROOT = Path(SPECPATH).parent
UI = ROOT / "ui"
datas = [(str(p), str(Path("ui") / p.relative_to(UI).parent)) for p in UI.rglob("*")
         if p.is_file() and p.name != "package.json"]

a = Analysis([str(ROOT / "src" / "hades" / "__main__.py")], pathex=[str(ROOT / "src")], datas=datas,
             hiddenimports=["webview.platforms.edgechromium", "webview.platforms.winforms", "pystray._win32", "clr"],
             excludes=["tkinter", "unittest", "pytest", "pygame", "numpy", "matplotlib", "scipy", "pandas", "IPython"])
pyz = PYZ(a.pure)
exe = EXE(pyz, a.scripts, a.binaries, a.datas, name="HadesControl", console=False, upx=False,
          icon=str(UI / "img" / "app-icon.ico"))

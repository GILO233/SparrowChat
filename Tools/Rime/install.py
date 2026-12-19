"""Build the isolated Windows x64 Rime helper and deploy its data for SparrowChat."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import urllib.request
import zipfile

source = Path(__file__).resolve().parent
target = source.parents[1] / "Assets/StreamingAssets/VRRime"
parser = argparse.ArgumentParser()
parser.add_argument("--cache", type=Path)
args = parser.parse_args()
cache = (args.cache or Path(tempfile.gettempdir()) / "vrpinyin-rime-downloads").resolve()
cache.mkdir(parents=True, exist_ok=True)

def fetch(filename, url, expected):
    path = cache / filename
    if not path.exists():
        print("Downloading", filename, flush=True)
        with urllib.request.urlopen("https://"+url, timeout=120) as response, path.open("wb") as dst:
            shutil.copyfileobj(response, dst)
    with path.open("rb") as f:
        if hashlib.file_digest(f, "sha256").hexdigest() not in (expected if isinstance(expected, tuple) else (expected,)):
            raise ValueError("Checksum mismatch. Check the pinned upstream version: "+str(path))
    return path

archive = fetch("librime.7z","github.com/rime/librime/releases/download/1.18.0/rime-1.18.0-Windows-msvc-x64.7z",
                "a10f0adabbe4aff889ce9555f9ebea9857d2ce565e25246efe9c9d878d3cbad7")
wx = fetch("wanxiang.zip","github.com/amzxyz/rime-wanxiang/releases/download/v18.2.4/rime-wanxiang-base.zip",
           "a62c2c580d343c679a0871c841fe7febae2caa612cdebe8efb553afe0dd0058d")
model = fetch("wanxiang-lts-zh-hans.gram","github.com/amzxyz/rime-wanxiang-data/releases/download/LTS/wanxiang-lts-zh-hans.gram",
              ("9dee9f9135e46dd953cfd4d233d566d839f2447738503d6047211b2313ef8bf6",
               "8faf066988a00fdd31e0d80f231e0b8db8ea78f3412b3214c700fd3ebb53af0e"))
licenses = [
    fetch("rime-LICENSE","raw.githubusercontent.com/rime/librime/1.18.0/LICENSE",
          "f67d27a6d2d586fcfed4b4c886a83747095396a39b6641e18e855086be2ec400"),
    fetch("wanxiang-LICENSE","raw.githubusercontent.com/amzxyz/rime-wanxiang/v18.2.4/LICENSE",
          "9e5f1b3c610b9c2da5c313bf81d577a7d1acec686bdb0384edefa6df0f90cd94")
]
vswhere = Path(os.environ["ProgramFiles(x86)"]) / "Microsoft Visual Studio/Installer/vswhere.exe"
vs = subprocess.check_output([vswhere, "-latest", "-products", "*", "-requires",
                              "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
                              "-property", "installationPath", "-utf8"],encoding="utf8").strip()
if not vs:
    raise RuntimeError("MSVC x64 is required")
with tempfile.TemporaryDirectory() as temp:
    root = Path(temp)
    subprocess.run(["tar","-xf",archive],cwd=root,check=True)
    shutil.copy(source/"bridge.cpp",root)
    shutil.copy(root/"dist/lib/rime.dll",root)
    (root/"compile.cmd").write_text(
        '@echo off\ncall "'+vs+'\\VC\\Auxiliary\\Build\\vcvars64.bat" >nul\n'
        'cl /nologo /O2 /EHsc /std:c++17 /utf-8 /Idist\\include bridge.cpp dist\\lib\\rime.lib /Fe:VRCompose.exe\n',
        encoding="mbcs")
    subprocess.run(["cmd.exe","/d","/c","compile.cmd"],cwd=root,check=True)
    with zipfile.ZipFile(wx) as z:
        z.extract("wanxiang.dict.yaml",root)
        for name in "zi jichu duoyin cuoyin diming mingren yiren".split():
            z.extract("dicts/"+name+".dict.yaml",root)
    for config in source.glob("*.yaml"):
        shutil.copy(config,root)
    subprocess.run([root/"VRCompose.exe","--build"],cwd=root,check=True)
    target.mkdir(parents=True,exist_ok=True)
    shutil.copytree(root/"build",target/"build",dirs_exist_ok=True)
    for filename in ("VRCompose.exe","rime.dll","version-info.txt"):
        shutil.copy(root/filename,target)
    for path in licenses:
        shutil.copy(path,target/(path.name+".txt"))
    shutil.copy(source/"NOTICE.txt",target)
    shutil.copy(model,target)
    print("Installed",target)

"""Compare top candidates with and without the grammar model; no live config changes."""
from pathlib import Path
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
engine = root / "Assets/StreamingAssets/VRRime"
queries = (root / "Tests/sentences.txt").read_text(encoding="utf8").splitlines()

def run(folder):
    result = subprocess.run([folder / "VRCompose.exe"], cwd=folder, check=True, timeout=45,
                            input="\n".join(queries).replace(" ", "'")+"\n",
                            encoding="utf8", stdout=subprocess.PIPE)
    lines = result.stdout.splitlines()
    assert lines[0] == "ready 1.18.0" and len(lines) == len(queries)+1
    return [line.split("\t")[0] for line in lines[1:]]

with tempfile.TemporaryDirectory() as temp:
    control = Path(temp)
    for name in ["rime.dll", "VRCompose.exe", "wanxiang-lts-zh-hans.gram"]:
        shutil.copyfile(engine/name, control/name)
    shutil.copytree(engine/"build", control/"build")
    schema = control / "build/vrwx.schema.yaml"
    text = schema.read_text(encoding="utf8")
    start = text.index("\ngrammar:")
    end = text.index("\nmenu:", start)
    schema.write_text(text[:start]+text[end:], encoding="utf8")
    before, after = run(control), run(engine)
    for code, a, b in zip(queries, before, after):
        if a != b:
            print(code, a, "->", b)
    print(sum(a != b for a,b in zip(before,after)), "changed out of", len(queries))

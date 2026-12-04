"""Packs the built plugin into the zip Decky installs."""

import json
import zipfile
from pathlib import Path

ROOT = Path(__file__).parent
NAME = json.loads((ROOT / "plugin.json").read_text())["name"]
VERSION = json.loads((ROOT / "package.json").read_text())["version"]

files = [ROOT / name for name in ("plugin.json", "package.json", "main.py", "dist/index.js")]
files += sorted((ROOT / "py_modules").rglob("*.py"))

output = ROOT / "out" / f"{NAME}-{VERSION}.zip"
output.parent.mkdir(exist_ok=True)

with zipfile.ZipFile(output, "w", zipfile.ZIP_DEFLATED) as archive:
    for file in files:
        archive.write(file, Path(NAME) / file.relative_to(ROOT))

    archive.write(ROOT.parent / "LICENSE", Path(NAME) / "LICENSE")

print(output)

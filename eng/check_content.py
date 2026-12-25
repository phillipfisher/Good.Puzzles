#!/usr/bin/env python3
"""Checks that the puzzles inside the app are byte for byte the locked content, with nothing missing or added."""
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
BUNDLED = ROOT / "src/Good.Puzzles.App/Resources/Raw/puzzles"


def files(folder):
    return {f.relative_to(folder).as_posix(): f.read_bytes() for f in folder.rglob("*") if f.is_file()}


def main():
    with tempfile.TemporaryDirectory() as folder:
        # The sync script itself refuses another commit, another catalog and changed packages.
        subprocess.run([sys.executable, str(ROOT / "eng/sync_content.py"), sys.argv[1], "--destination", folder], check=True)
        expected, bundled = files(Path(folder)), files(BUNDLED)
    changed = sorted(n for n in expected.keys() | bundled.keys() if expected.get(n) != bundled.get(n))
    if changed:
        raise SystemExit("The bundled puzzles are not the locked ones: " + ", ".join(changed))
    print(f"All {len(bundled)} bundled content files are the locked ones.")


if __name__ == "__main__":
    main()

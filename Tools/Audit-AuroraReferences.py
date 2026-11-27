"""Read-only audit of serialized Unity asset GUID references, including package assets."""
from __future__ import annotations

import argparse
import re
from collections import defaultdict
from pathlib import Path


GUID = re.compile(rb"\bguid:\s*([0-9a-fA-F]{32})\b")
SERIALIZED = {".unity", ".prefab", ".mat", ".asset", ".controller", ".overridecontroller", ".anim", ".playable", ".meta"}


def audit(project: Path) -> int:
    owners: dict[bytes, list[Path]] = defaultdict(list)
    for root in (project / "Assets", project / "Packages", project / "Library" / "PackageCache"):
        if not root.is_dir():
            continue
        for meta in root.rglob("*.meta"):
            match = re.search(rb"(?m)^guid:\s*([0-9a-fA-F]{32})\s*$", meta.read_bytes())
            if match:
                owners[match[1].lower()].append(meta)

    missing: dict[bytes, set[str]] = defaultdict(set)
    checked = 0
    for root in (project / "Assets", project / "ProjectSettings"):
        for asset in root.rglob("*"):
            if not asset.is_file() or asset.suffix.lower() not in SERIALIZED:
                continue
            with asset.open("rb") as stream:
                prefix = stream.read(64)
                if asset.suffix.lower() != ".meta" and not prefix.startswith(b"%YAML"):
                    continue
                text = prefix + stream.read()
            checked += 1
            for match in GUID.finditer(text):
                guid = match[1].lower()
                # Unity's engine resources use reserved zero-prefix GUIDs.
                if guid.startswith(b"0000000000000000") or guid in owners:
                    continue
                line = text.count(b"\n", 0, match.start()) + 1
                missing[guid].add(f"{asset.relative_to(project)}:{line}")

    print(f"Serialized files checked: {checked}; known GUIDs: {len(owners)}")
    for guid, locations in sorted(missing.items()):
        print(f"FAIL: unresolved GUID {guid.decode()}")
        for location in sorted(locations)[:12]:
            print(f"  {location}")
        if len(locations) > 12:
            print(f"  ... and {len(locations) - 12} more references")
    print(f"Outcome: {'FAIL' if missing else 'PASS'}; unresolved GUIDs: {len(missing)}")
    return 1 if missing else 0


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", type=Path, default=Path(__file__).resolve().parent.parent)
    args = parser.parse_args()
    raise SystemExit(audit(args.project.resolve()))

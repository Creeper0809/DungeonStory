"""Keep the two newest standalone Unity builds under Artifacts/QA. Preview by default."""
import argparse
import json
import os
from pathlib import Path
import shutil
import stat
import subprocess


ROOT = Path(__file__).resolve().parents[2]
QA = ROOT / "Artifacts" / "QA"
PLAYER_FILES = {
    "DungeonStory.exe", "DungeonStory_Data", "UnityPlayer.dll", "MonoBleedingEdge",
    "D3D12", "UnityCrashHandler64.exe", "DungeonStory_BurstDebugInformation_DoNotShip",
    "WinPixEventRuntime.dll",
}


def linked(path):
    info = path.lstat()
    return stat.S_ISLNK(info.st_mode) or bool(getattr(info, "st_file_attributes", 0) & 0x400)


def fail(error):
    raise error


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true", help="remove the listed old builds")
    args = parser.parse_args()
    if not QA.is_dir() or QA.resolve(strict=True) != QA:
        raise ValueError(f"Expected a local project QA directory at {QA}")
    builds = []
    for folder, dirs, files in os.walk(QA, onerror=fail):
        path = Path(folder)
        dirs[:] = [name for name in dirs if not linked(path / name)]
        if "DungeonStory.exe" in files and "DungeonStory_Data" in dirs:
            stamp = path / "DungeonStory_Data" / "globalgamemanagers"
            if stamp.is_file() and (path / "UnityPlayer.dll").is_file():
                builds.append((stamp.stat().st_mtime_ns, path))
            dirs.clear()
    builds.sort(reverse=True)
    tracked = subprocess.check_output(["git", "ls-files", "-z", "--", "Artifacts"], cwd=ROOT)
    protected = {ROOT / os.fsdecode(name) for name in tracked.split(b"\0") if name}
    fixture_list = ROOT / "tools/Repository/required-fixtures.json"
    for row in json.loads(fixture_list.read_text(encoding="utf-8-sig"))["files"]:
        protected.add(ROOT / row["path"])

    for _, path in builds[:2]:
        print("KEEP", path.relative_to(ROOT))
    old = [path for _, path in builds[2:]]
    for path in old:
        resolved = path.resolve(strict=True)
        if resolved != path or QA not in resolved.parents:
            raise ValueError(f"Unexpected deletion path: {path}")
        if any(p.is_relative_to(path) for p in protected):
            raise ValueError(f"Protected input in {path}")
        extras = {p.name for p in path.iterdir()} - PLAYER_FILES
        if extras:
            raise ValueError(f"Unexpected files in {path}: {sorted(extras)}")
        # Refuse junctions and symlinks at every depth before recursively removing anything.
        for folder, dirs, files in os.walk(path, onerror=fail):
            if any(linked(Path(folder) / n) for n in dirs + files):
                raise ValueError(f"Linked file or directory in {folder}")
        if not args.apply:
            print("REMOVE", path.relative_to(ROOT))
    free = shutil.disk_usage(QA).free
    if args.apply:
        for path in old:
            shutil.rmtree(path)
    print(f"{'Removed' if args.apply else 'Would remove'} {len(old)} of {len(builds)} builds")
    if args.apply:
        print(f"Volume free-space change: {(shutil.disk_usage(QA).free - free) / 2**30:,.2f} GiB")


if __name__ == "__main__":
    main()

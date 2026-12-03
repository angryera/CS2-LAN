#!/usr/bin/env python3
"""Create and verify a ZIP backup of this workspace without Unity caches or Git."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import stat
import sys
import time
import zipfile
from datetime import datetime


UNITY_EXCLUDED = {".git", "library", "temp", "logs", "obj", "build", "builds", ".vs"}
COMPRESSED_SUFFIXES = {".png", ".jpg", ".jpeg", ".ogg", ".mp3", ".mp4", ".zip", ".7z", ".gz", ".webp"}


def is_link(path):
    """Reject junctions as well as symlinks instead of silently losing their data."""
    attrs = getattr(path.lstat(), "st_file_attributes", 0)
    return path.is_symlink() or bool(attrs & getattr(stat, "FILE_ATTRIBUTE_REPARSE_POINT", 0x400))


def inventory(root):
    entries = {}

    def add(path):
        if is_link(path):
            raise ValueError(f"Linked file needs a separate backup: {path}")
        details = path.stat()
        if not stat.S_ISREG(details.st_mode):
            raise ValueError(f"Cannot back up a non-regular file: {path}")
        entries[path.relative_to(root).as_posix()] = (details.st_size, details.st_mtime_ns)

    for path in sorted(root.iterdir()):
        if path.is_file():
            # A Git worktree may use a .git file instead of a directory.
            if path.name.lower() != ".git":
                add(path)
    for folder in (root / "UnityProject", root / "Tools"):
        if not folder.exists():
            continue
        if is_link(folder):
            raise ValueError(f"Linked directory needs a separate backup: {folder}")

        def walk_error(error):
            raise error

        for current, dirs, names in os.walk(folder, followlinks=False, onerror=walk_error):
            current = Path(current)
            dirs[:] = sorted(d for d in dirs if d.lower() != ".git")
            if current == root / "UnityProject":
                dirs[:] = [d for d in dirs if d.lower() not in UNITY_EXCLUDED]
            if folder == root / "Tools":
                dirs[:] = [d for d in dirs if d != "__pycache__"]
            for name in dirs:
                if is_link(current / name):
                    raise ValueError(f"Linked directory needs a separate backup: {current / name}")
            for name in sorted(names):
                if name.lower() != ".git":
                    add(current / name)
    return dict(sorted(entries.items()))


def validate_destination(root, destination):
    # A dedicated workspace/Backups folder is fine, but never write into assets
    # or source tools that this backup will read.
    if destination == root:
        raise ValueError("Choose a backup subfolder or a folder outside the project, not the project root itself.")
    for protected in (root / "UnityProject", root / "Tools"):
        if destination == protected or protected in destination.parents:
            raise ValueError(f"Choose a backup folder outside {protected}.")


def backup(root, destination):
    root = Path(root).resolve()
    destination = Path(destination).resolve()
    for relative in ("UnityProject/Assets", "UnityProject/Packages/manifest.json",
                     "UnityProject/ProjectSettings/ProjectVersion.txt"):
        if not (root / relative).exists():
            raise ValueError(f"Required Unity project path is missing: {root / relative}")
    validate_destination(root, destination)
    destination.mkdir(parents=True, exist_ok=True)
    entries = inventory(root)
    total = sum(size for size, _ in entries.values())
    if shutil.disk_usage(destination).free < total + 256 * 1024**2:
        raise ValueError(f"Not enough free space. Allow at least {total / 1024**3 + 0.25:.2f} GiB.")

    stamp = datetime.now().astimezone().strftime("%Y-%m-%d_%H-%M-%S_%f")
    archive = destination / f"{root.name}_UnityProject_{stamp}.zip"
    partial = archive.with_suffix(".zip.partial")
    manifest_name = f"{root.name}/BACKUP_MANIFEST.json"
    # A restored backup contains the previous manifest; replace it with this one.
    packed_entries = {name: info for name, info in entries.items() if name != "BACKUP_MANIFEST.json"}
    manifest = {
        "created_at": datetime.now().astimezone().isoformat(),
        "source": str(root),
        "file_count": len(packed_entries),
        "source_bytes": sum(size for size, _ in packed_entries.values()),
        "included": ["UnityProject assets, .meta files, packages, settings and user settings",
                     "Tools (except __pycache__)", "Project-root files"],
        "excluded": ["Git metadata", "UnityProject generated folders: " + ", ".join(sorted(UNITY_EXCLUDED - {".git"})),
                     ".local extraction intermediates", "depots raw game data", "Build compiled output", "Temp"],
        "restore": f"Extract the ZIP, then open {root.name}/UnityProject in Unity Hub using the version in ProjectSettings/ProjectVersion.txt. Unity will rebuild Library and download packages.",
        "files": [{"path": name, "bytes": size} for name, (size, _) in packed_entries.items()],
    }
    print(f"Backing up {len(packed_entries):,} files ({manifest['source_bytes'] / 1024**3:.2f} GiB).", flush=True)
    print(f"Destination: {archive}", flush=True)
    completed = 0
    last_report = time.monotonic()
    created_partial = False
    try:
        with zipfile.ZipFile(partial, "x", compression=zipfile.ZIP_DEFLATED,
                             compresslevel=1, allowZip64=True) as output:
            created_partial = True
            for name, (size, modified) in packed_entries.items():
                path = root / name
                before = path.stat()
                if (before.st_size, before.st_mtime_ns) != (size, modified):
                    raise RuntimeError(f"File changed during backup: {name}. Save your work and try again.")
                compression = zipfile.ZIP_STORED if path.suffix.lower() in COMPRESSED_SUFFIXES else zipfile.ZIP_DEFLATED
                output.write(path, f"{root.name}/{name}", compress_type=compression,
                             compresslevel=1 if compression == zipfile.ZIP_DEFLATED else None)
                after = path.stat()
                if (after.st_size, after.st_mtime_ns) != (size, modified):
                    raise RuntimeError(f"File changed during backup: {name}. Save your work and try again.")
                completed += size
                if time.monotonic() - last_report >= 15:
                    print(f"Writing ZIP: {completed / max(1, manifest['source_bytes']):.0%}", flush=True)
                    last_report = time.monotonic()
            output.writestr(manifest_name, json.dumps(manifest, indent=2))

        print("Verifying all files in the ZIP...", flush=True)
        with zipfile.ZipFile(partial) as output:
            expected = {f"{root.name}/{name}": size for name, (size, _) in packed_entries.items()}
            members = output.infolist()
            if len(members) != len(expected) + 1 or set(output.namelist()) != set(expected) | {manifest_name}:
                raise RuntimeError("ZIP file list does not match the project.")
            checked = 0
            last_report = time.monotonic()
            for member in members:
                if member.filename != manifest_name and member.file_size != expected[member.filename]:
                    raise RuntimeError(f"ZIP file size does not match: {member.filename}")
                # Reading every entry to EOF also verifies its CRC.
                with output.open(member) as stream:
                    while True:
                        chunk = stream.read(4 * 1024**2)
                        if not chunk:
                            break
                        checked += len(chunk)
                if time.monotonic() - last_report >= 15:
                    print(f"Verifying ZIP: {min(1, checked / max(1, manifest['source_bytes'])):.0%}", flush=True)
                    last_report = time.monotonic()
        if inventory(root) != entries:
            raise RuntimeError("Project files changed during backup. Save your work and try again.")

        print("Calculating SHA-256 checksum...", flush=True)
        digest = hashlib.sha256()
        with partial.open("rb") as stream:
            for chunk in iter(lambda: stream.read(8 * 1024**2), b""):
                digest.update(chunk)
        # Publish a .zip only after all checks pass. Existing backups are untouched.
        partial.rename(archive)
    except BaseException:
        if created_partial and partial.exists():
            partial.unlink()
        raise

    checksum = archive.with_suffix(".zip.sha256")
    try:
        with checksum.open("x", encoding="utf-8") as output:
            output.write(f"{digest.hexdigest()}  {archive.name}\n")
    except OSError as error:
        print(f"Backup is verified, but the checksum file could not be saved: {error}", file=sys.stderr)
    print(f"Backup complete and verified: {archive}", flush=True)
    print(f"ZIP size: {archive.stat().st_size / 1024**3:.2f} GiB", flush=True)
    return archive


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destination", nargs="?", help="Backup folder; omitted = prompt for a folder")
    args = parser.parse_args()
    root = Path(__file__).resolve().parent.parent
    try:
        destination = args.destination
        if destination is None:
            default = root.parent / "Backups"
            print("Save your Unity scenes and scripts before starting. Unsaved changes cannot be backed up.")
            destination = input(f"Backup directory [{default}]: ").strip() or str(default)
        destination = os.path.expandvars(destination.strip().strip('"'))
        if not destination:
            raise ValueError("Please enter a backup directory.")
        backup(root, Path(destination).expanduser())
    except (KeyboardInterrupt, EOFError):
        print("\nBackup cancelled.", file=sys.stderr)
        return 130
    except Exception as error:
        print(f"Backup failed: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())

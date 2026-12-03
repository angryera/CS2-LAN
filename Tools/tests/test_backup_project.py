"""Small, isolated backup fixtures; these never archive the real Unity project."""

import contextlib
import hashlib
import importlib.util
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest import mock
import zipfile


PROJECT = Path(__file__).resolve().parents[2]
SCRIPT = PROJECT / "Tools" / "Backup-Project.py"
spec = importlib.util.spec_from_file_location("backup_project", SCRIPT)
backup_project = importlib.util.module_from_spec(spec)
spec.loader.exec_module(backup_project)


class BackupProjectTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix="unity-backup-test-")
        self.addCleanup(temporary.cleanup)
        self.temporary = Path(temporary.name)
        self.root = self.temporary / "CS2 Fixture & wow!"
        self.root.mkdir()
        self.destination = self.temporary / "Saved backups & snapshots!"
        self.included = {
            "README.md": b"Restore instructions\n",
            ".gitignore": b"/UnityProject/Assets/Maps/\n",
            ".hidden-note": b"Keep hidden project files\n",
            "Backup.bat": (PROJECT / "Backup.bat").read_bytes(),
            "Tools/Backup-Project.py": SCRIPT.read_bytes(),
            "Tools/helper.py": b"print('helper')\n",
            "UnityProject/Assets/Maps/dust2/map.bin": bytes(range(256)) * 8,
            "UnityProject/Assets/Maps/dust2/map.bin.meta": b"guid: retained-map-guid\n",
            "UnityProject/Assets/Build/intentional.asset": b"This is a real asset\n",
            "UnityProject/Assets/Temp/intentional.asset": b"Also a real asset\n",
            "UnityProject/Assets/textures/preview.png": b"stored-image-fixture\x00\xff",
            "UnityProject/Assets/notes/caf\u00e9.txt": "Unicode filename and contents: caf\u00e9".encode(),
            "UnityProject/Packages/manifest.json": b'{"dependencies":{}}\n',
            "UnityProject/Packages/packages-lock.json": b'{"dependencies":{}}\n',
            "UnityProject/ProjectSettings/ProjectVersion.txt": b"m_EditorVersion: 2021.3.45f2\n",
            "UnityProject/ProjectSettings/ProjectSettings.asset": b"settings\n",
            "UnityProject/UserSettings/EditorUserSettings.asset": b"user settings\n",
        }
        excluded = {
            ".git/config": b"Git metadata",
            ".local/extraction.bin": b"Extraction intermediate",
            "depots/raw-game.bin": b"Game data",
            "Build/viewer.exe": b"Compiled output",
            "Temp/scratch.txt": b"Scratch",
            "UnityProject/.git/config": b"Nested Git metadata",
            "UnityProject/Assets/vendor/.git/config": b"Nested asset Git metadata",
            "Tools/.git/config": b"Nested tool Git metadata",
            "Tools/__pycache__/helper.pyc": b"Python cache",
            "Tools/subdirectory/__pycache__/other.pyc": b"Nested Python cache",
        }
        for folder in ("Library", "TEMP", "Logs", "Obj", "Build", "Builds", ".vs"):
            excluded[f"UnityProject/{folder}/generated.bin"] = b"Generated data"
        for name, contents in {**self.included, **excluded}.items():
            self.write_source(name, contents)

    def write_source(self, name, contents):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(contents)
        return path

    def run_backup(self, destination=None):
        with contextlib.redirect_stdout(io.StringIO()):
            return backup_project.backup(self.root, destination or self.destination)

    def assert_no_new_archive(self):
        self.assertFalse(list(self.destination.glob("*.zip.partial")))
        self.assertFalse(list(self.destination.glob("*.zip.sha256")))
        self.assertEqual(list(self.destination.glob("*.zip")), [self.destination / "previous.zip"])
        self.assertEqual((self.destination / "previous.zip").read_bytes(), b"existing backup")

    def preserve_existing_backup(self):
        self.destination.mkdir()
        (self.destination / "previous.zip").write_bytes(b"existing backup")

    def test_archive_preserves_content_scope_and_checksum(self):
        archive = self.run_backup()
        prefix = self.root.name + "/"
        with zipfile.ZipFile(archive) as output:
            self.assertIsNone(output.testzip())
            self.assertEqual(set(output.namelist()),
                             {prefix + name for name in self.included} | {prefix + "BACKUP_MANIFEST.json"})
            for name, contents in self.included.items():
                with self.subTest(path=name):
                    self.assertEqual(output.read(prefix + name), contents)
            manifest = json.loads(output.read(prefix + "BACKUP_MANIFEST.json"))
            self.assertEqual(manifest["file_count"], len(self.included))
            self.assertEqual(manifest["source_bytes"], sum(map(len, self.included.values())))
            self.assertEqual({entry["path"]: entry["bytes"] for entry in manifest["files"]},
                             {name: len(contents) for name, contents in self.included.items()})
        self.assertEqual(archive.with_suffix(".zip.sha256").read_text(encoding="utf-8"),
                         f"{hashlib.sha256(archive.read_bytes()).hexdigest()}  {archive.name}\n")
        self.assertFalse(list(self.destination.glob("*.partial")))

    def test_protected_destinations_fail_before_creating_output(self):
        destinations = (self.root, self.root / "UnityProject", self.root / "UnityProject/Assets/Backups",
                        self.root / "Tools", self.root / "Tools/Nested backups")
        for destination in destinations:
            with self.subTest(destination=destination):
                with self.assertRaises(ValueError):
                    self.run_backup(destination)
                self.assertFalse(list(destination.glob("*.zip")))
                self.assertFalse(list(destination.glob("*.partial")))

    def test_workspace_backups_directory_does_not_include_existing_backups(self):
        destination = self.root / "Backups"
        destination.mkdir()
        (destination / "older.zip").write_bytes(b"old archive")
        first = self.run_backup(destination)
        second = self.run_backup(destination)
        self.assertNotEqual(first, second)
        for archive in (first, second):
            with zipfile.ZipFile(archive) as output:
                self.assertFalse(any("/Backups/" in name for name in output.namelist()))
        self.assertEqual((destination / "older.zip").read_bytes(), b"old archive")

    def test_source_mutation_cleans_partial_and_preserves_existing_backup(self):
        self.preserve_existing_backup()
        changed = self.root / "UnityProject/Assets/Maps/dust2/map.bin"
        original_write = zipfile.ZipFile.write

        def mutate_after_write(output, filename, *args, **kwargs):
            result = original_write(output, filename, *args, **kwargs)
            if Path(filename) == changed:
                changed.write_bytes(b"A file changed while Unity was saving")
            return result

        with mock.patch.object(zipfile.ZipFile, "write", mutate_after_write):
            with self.assertRaisesRegex(RuntimeError, "File changed during backup"):
                self.run_backup()
        self.assert_no_new_archive()

    def test_new_source_file_is_detected_by_final_inventory(self):
        self.preserve_existing_backup()
        original_write = zipfile.ZipFile.write

        def create_new_source(output, filename, *args, **kwargs):
            result = original_write(output, filename, *args, **kwargs)
            self.write_source("UnityProject/Assets/created-during-backup.asset", b"new asset")
            return result

        with mock.patch.object(zipfile.ZipFile, "write", create_new_source):
            with self.assertRaisesRegex(RuntimeError, "Project files changed during backup"):
                self.run_backup()
        self.assert_no_new_archive()

    def test_source_read_failure_cleans_partial_and_preserves_existing_backup(self):
        self.preserve_existing_backup()
        with mock.patch.object(zipfile.ZipFile, "write", side_effect=PermissionError("fixture locked file")):
            with self.assertRaisesRegex(PermissionError, "fixture locked file"):
                self.run_backup()
        self.assert_no_new_archive()

    def test_prompt_accepts_quoted_destination(self):
        result = subprocess.run([sys.executable, str(self.root / "Tools/Backup-Project.py")],
                                cwd=self.temporary, input=f'"{self.destination}"\n',
                                text=True, capture_output=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Backup directory", result.stdout)
        self.assertEqual(len(list(self.destination.glob("*.zip"))), 1)

    @unittest.skipUnless(os.name == "nt", "Windows batch launcher")
    def test_batch_forwards_quoted_paths_from_unrelated_working_directory(self):
        result = self.run_batch(self.destination)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Backup complete and verified", result.stdout)
        self.assertEqual(len(list(self.destination.glob("*.zip"))), 1)
        self.assertNotIn("Press any key", result.stdout)

    @unittest.skipUnless(os.name == "nt", "Windows batch launcher")
    def test_batch_returns_failure_status_for_invalid_destination(self):
        result = self.run_batch(self.root / "UnityProject/Assets/Backups")
        self.assertNotEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Backup failed:", result.stderr)
        self.assertFalse((self.root / "UnityProject/Assets/Backups").exists())

    def run_batch(self, destination):
        launcher = self.root / "Backup.bat"
        command_processor = os.environ.get("COMSPEC", "cmd.exe")
        command = f'"{command_processor}" /d /v:off /s /c ""{launcher}" "{destination}""'
        return subprocess.run(command, cwd=self.temporary, input="", text=True,
                              capture_output=True, timeout=30)


if __name__ == "__main__":
    unittest.main()

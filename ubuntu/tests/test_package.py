"""Exercise only temporary, synthetic source files, without running the app."""
import importlib.util
import io
from pathlib import Path
import tarfile
import tempfile
import unittest


spec = importlib.util.spec_from_file_location("flowisland_pack", Path(__file__).resolve().parents[1] / "package.py")
pack = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pack)


def members(raw):
    with tarfile.open(fileobj=io.BytesIO(raw), mode="r:gz") as archive:
        result = {}
        for item in archive:
            if item.isreg():
                result[item.name] = item.mode, archive.extractfile(item).read()
            elif not item.isdir() or item.mode != 0o755:
                raise AssertionError("unexpected entry type or directory mode")
        return result


class PackagingTests(unittest.TestCase):
    version = "1.0.20261224"

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name) / "测试 路径" / "ubuntu"
        self.out = Path(temp.name) / "release"
        self.lib = self.root / "flowisland"
        self.lib.mkdir(parents=True)
        for filename in ("__main__.py", "__init__.py", "quota.py", "ui.py", "system.py", "settings.py"):
            (self.lib / filename).write_bytes(b"# sample\r\n")
        (self.lib / "icon.svg").write_bytes(b'<svg xmlns="http://www.w3.org/2000/svg"/>')
        (self.root / "README.md").write_bytes(b"# Demo\n")
        for filename in (".env", "settings.json", "private.db", ".secret.py", "backup.bak.py", "state.pyc"):
            (self.lib / filename).write_bytes(b"not for distribution")

    def build(self):
        return pack.package(self.root, self.version, self.out)

    def test_pet_files_are_allowlisted_in_both_formats(self):
        (self.lib / "pet_animation.py").write_bytes(b"# module")
        target = self.lib / "pets"
        target.mkdir()
        with self.assertRaises(ValueError):
            self.build()
        for name in ("spider-duo.txt", "spider-duo.png", "private.png"):
            (target / name).write_bytes(b"fixture")
        _, deb, portable = pack.manifests(self.root, self.version)
        for archive in (deb, portable):
            self.assertEqual({Path(k).name for k in archive if "/pets/" in k},
                             {"spider-duo.txt", "spider-duo.png"})

    def test_debian_layout_and_metadata(self):
        deb, _ = self.build()
        self.assertEqual(deb.name, "flowisland_1.0.20261224_all.deb")
        stream = io.BytesIO(deb.read_bytes())
        self.assertEqual(stream.read(8), b"!<arch>\n")
        chunks = []
        for name in ("debian-binary", "control.tar.gz", "data.tar.gz"):
            header = stream.read(60)
            self.assertEqual(header[:16].strip().decode(), name)
            self.assertEqual(header[-2:], b"`\n")
            size = int(header[48:58])
            chunks.append(stream.read(size))
            if size % 2:
                self.assertEqual(stream.read(1), b"\n")
        self.assertFalse(stream.read())
        self.assertEqual(chunks[0], b"2.0\n")
        control = members(chunks[1])
        self.assertEqual(set(control), {"./control"})
        metadata = control["./control"][1].decode()
        self.assertIn("Version: " + self.version + "\n", metadata)
        self.assertIn("Architecture: all\n", metadata)
        self.assertIn("Depends: python3 (>= 3.10), python3-pyqt6, libqt6svg6\n", metadata)
        self.assertIn("x11-utils, pciutils", metadata)
        data = members(chunks[2])
        mode, script = data["./usr/bin/flowisland"]
        self.assertEqual(mode, 0o755)
        self.assertIn(b'cd /usr/lib/flowisland\n', script)
        self.assertTrue(script.endswith(b' -E -s -B -m flowisland "$@"\n'))
        self.assertIn("./usr/lib/flowisland/flowisland/__main__.py", data)
        self.assertIn("./usr/share/icons/hicolor/scalable/apps/flowisland.svg", data)
        desktop = data["./usr/share/applications/flowisland.desktop"][1].decode()
        for field in ["StartupWMClass=FlowIsland", "Exec=flowisland", "Icon=flowisland", "Name[zh_CN]="]:
            self.assertIn(field, desktop)
        for flag in ("--home", "--quota", "--hardware"):
            self.assertIn("Exec=flowisland " + flag + "\n", desktop)
        self.assertNotIn("./usr/share/doc/flowisland/copyright", data)
        self.assertFalse(any(b"not for distribution" in content for _, content in data.values()))

    def test_portable_layout(self):
        (self.root.parent / "LICENSE").write_bytes(b"Fixture license")
        deb, tar = self.build()
        self.assertEqual(tar.name, "FlowIsland-1.0.20261224-ubuntu.tar.gz")
        files = members(tar.read_bytes())
        self.assertTrue(all(name.startswith("FlowIsland/") for name in files))
        self.assertEqual(files["FlowIsland/LICENSE"], (0o644, b"Fixture license"))
        self.assertEqual(files["FlowIsland/lib/flowisland/settings.py"], (0o644, b"# sample\n"))
        self.assertTrue(files["FlowIsland/flowisland"][1].startswith(b"#!/bin/sh\n"))
        self.assertIn(b'"$@"', files["FlowIsland/flowisland"][1])
        self.assertEqual(files["FlowIsland/flowisland"][0], 0o755)
        self.assertFalse(any(b"not for distribution" in content for _, content in files.values()))
        self.assertTrue(deb.is_file())

    def test_repeatable_and_read_only_verification(self):
        first = [p.read_bytes() for p in self.build()]
        (self.lib / "quota.py").write_bytes(b"# sample\n")
        rebuilt = self.build()
        self.assertEqual(first, [p.read_bytes() for p in rebuilt])
        self.assertEqual(pack.package(self.root, self.version, self.out, True), rebuilt)
        (self.lib / "quota.py").write_bytes(b"# edited\n")
        with self.assertRaises(ValueError):
            pack.package(self.root, self.version, self.out, True)
        self.assertEqual(first, [p.read_bytes() for p in rebuilt])

    def test_reject_modified_archive(self):
        deb, tar = self.build()
        original = deb.read_bytes()
        for damaged in (b"FAKE" + original[4:], original[:-1], original + b"more",
                        original.replace(b"100644", b"100777", 1)):
            deb.write_bytes(damaged)
            with self.assertRaises((ValueError, OSError, EOFError)):
                pack.package(self.root, self.version, self.out, True)
        deb.write_bytes(original)
        tar.write_bytes(tar.read_bytes() + b"\x00")
        with self.assertRaises(ValueError):
            pack.package(self.root, self.version, self.out, True)
        _, _, files = pack.manifests(self.root, self.version)
        files["FlowIsland/flowisland"] = (0o644, pack.PORTABLE.encode())
        tar.write_bytes(pack.pack_tar(files, ""))
        with self.assertRaises(ValueError):
            pack.package(self.root, self.version, self.out, True)

    def test_reject_bad_sources_and_names(self):
        for version in ("../bad", "not-a-number", "1\nExtra: bad", "1/2", "-1"):
            with self.assertRaises(ValueError):
                pack.package(self.root, version, self.out)
        for path in ("../local", "/etc/file", "usr/../file", r"usr\file"):
            with self.assertRaises(ValueError):
                pack.add({}, path, b"text")
        (self.lib / "ui.py").unlink()
        with self.assertRaises(ValueError):
            self.build()
        self.assertFalse(self.out.exists())


if __name__ == "__main__":
    unittest.main()

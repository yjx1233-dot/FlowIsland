"""Synthetic manifests and tiny inert ELF headers. No network, sudo or real CLI."""

import hashlib
import io
import json
import os
from pathlib import Path
import sys
import tarfile
import tempfile
from threading import Event
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from flowisland import installer as ins


def archive(machine=62, name="antigravity", kind=tarfile.REGTYPE):
    data = b"\x7fELF\x02\x01\x01" + bytes(11) + machine.to_bytes(2, "little") + bytes(256)
    payload = io.BytesIO()
    with tarfile.open(fileobj=payload, mode="w:gz") as output:
        entry = tarfile.TarInfo(name)
        entry.type = kind
        entry.size = len(data)
        output.addfile(entry, io.BytesIO(data))
    return payload.getvalue(), data


class Response(io.BytesIO):
    status = 200

    def __init__(self, url, data, length=None):
        super().__init__(data)
        self.geturl = lambda: url
        self.headers = {"Content-Length": str(len(data) if length is None else length)}


class InstallTests(unittest.TestCase):
    def setUp(self):
        home = tempfile.TemporaryDirectory()
        self.addCleanup(home.cleanup)
        self.home = Path(home.name).resolve()
        self.target = self.home / ".local/share/flowisland/tools/agy"
        self.cancel = Event()
        self.progress, self.urls = [], []
        self.arch = "x86_64"
        self.payload, self.expected = archive()
        self.url = ins._BUCKET + "1.6.4-4620199824064512/linux-x64/cli_linux_x64.tar.gz"
        self.metadata, self.length = {}, None
        for change in (
                patch.object(ins.platform, "system", return_value="Linux"),
                patch.object(ins.platform, "machine", side_effect=lambda: self.arch),
                patch.object(Path, "home", return_value=self.home),
                patch.object(ins.quota, "_locations", return_value=[self.target]),
                patch.object(ins.urllib.request, "build_opener", return_value=self),
                patch.object(ins, "_ARCHIVE_RANGE", (64, 4096)),
                patch.object(ins, "_BINARY_RANGE", (64, 4096))):
            change.start()
            self.addCleanup(change.stop)

    def open(self, request, timeout):
        url = request.full_url
        self.urls.append(url)
        self.assertGreater(timeout, 0)
        if url.startswith(ins._MANIFEST):
            metadata = {"version": "1.6.4", "url": self.url,
                        "sha512": hashlib.sha512(self.payload).hexdigest(), **self.metadata}
            return Response(url, json.dumps(metadata).encode())
        self.assertEqual(url, self.url)
        return Response(url, self.payload, self.length)

    def install(self, progress=None):
        return ins.install_agy(self.cancel, progress or self.progress.append)

    def rejected(self):
        with self.assertRaises(ins.InstallError):
            self.install()
        self.assertFalse(self.target.exists())
        self.assertFalse(list(self.target.parent.glob(".agy-*")))

    def test_verified_install_and_reuse(self):
        self.assertEqual(self.install(), str(self.target))
        self.assertEqual(self.urls, [ins._MANIFEST + "linux_amd64.json", self.url])
        self.assertEqual(self.progress, sorted(set(self.progress)))
        self.assertEqual((self.progress[0], self.progress[-1]), (0, 100))
        self.assertEqual(self.target.read_bytes(), self.expected)
        self.assertEqual(list(self.target.parent.iterdir()), [self.target])
        if os.name == "posix":
            self.assertEqual(self.target.stat().st_mode & 0o777, 0o700)
        self.assertEqual(ins.quota.discover("agy"), str(self.target))
        self.assertEqual(self.install(), str(self.target))
        self.assertEqual(len(self.urls), 2)

    def test_arm64_has_different_storage_suffix(self):
        self.arch = "aarch64"
        self.payload, self.expected = archive(183)
        self.url = ins._BUCKET + "1.6.4-4620199824064512/linux-arm/cli_linux_arm64.tar.gz"
        self.assertEqual(self.install(), str(self.target))
        self.assertEqual(self.urls, [ins._MANIFEST + "linux_arm64.json", self.url])
        self.assertEqual(self.target.read_bytes(), self.expected)

    def test_architecture_and_cancellation_before_network(self):
        self.arch = "i386"
        self.rejected()
        self.arch = "x86_64"
        self.cancel.set()
        self.rejected()
        self.assertFalse(self.urls)

    def test_reject_manifest_before_following_url(self):
        for invalid in ({"sha512": "0" * 127}, {"version": "2.0.0"}, {"url": None},
                        {"url": self.url.replace("https:", "http:")},
                        {"url": self.url.replace("googleapis.com", "googleapis.com.example")},
                        {"url": self.url.replace("antigravity-public", "different-bucket")},
                        {"url": self.url + "?extra=1"}, {"url": self.url.replace("linux-x64", "linux-arm")}):
            self.urls.clear()
            self.metadata = invalid
            self.rejected()
            self.assertEqual(self.urls, [ins._MANIFEST + "linux_amd64.json"])
        with self.assertRaises(ins.InstallError):
            ins._NoRedirect().redirect_request(None, None, 302, "", {}, "https://other.example")

    def test_bad_payloads(self):
        self.metadata = {"sha512": "0" * 128}
        self.rejected()
        self.metadata = {}
        for size in (-1, 1, 4097, len(self.payload) + 1, len(self.payload) - 1):
            self.length = size
            self.rejected()
        self.length = None
        for bad in (archive(machine=183), archive(name="../outside"), archive(kind=tarfile.SYMTYPE),
                    archive(kind=tarfile.LNKTYPE), archive(name="other")):
            self.payload, _ = bad
            self.rejected()
        self.assertFalse((self.target.parent / "outside").exists())

    def test_cancel_transfer_and_decompression(self):
        for point in (1, 88, 99):
            self.cancel.clear()
            with self.assertRaisesRegex(ins.InstallError, "取消"):
                self.install(lambda n: self.cancel.set() if n >= point else None)
            self.assertFalse(self.target.exists())
            self.assertFalse(list(self.target.parent.glob(".agy-*")))

    def test_destination_appearing_mid_install_is_untouched(self):
        def competing_install(percent):
            if percent == 99:
                self.target.write_bytes(b"already here")
        with self.assertRaisesRegex(ins.InstallError, "未覆盖"):
            self.install(competing_install)
        self.assertEqual(self.target.read_bytes(), b"already here")
        self.assertEqual(list(self.target.parent.iterdir()), [self.target])

    def test_does_not_replace_existing_invalid_path(self):
        self.target.mkdir(parents=True)
        with self.assertRaisesRegex(ins.InstallError, "未覆盖"):
            self.install()
        self.assertTrue(self.target.is_dir())
        self.assertFalse(self.urls)


if __name__ == "__main__":
    unittest.main()

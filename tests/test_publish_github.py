"""Exercise the release workflow with synthetic local files and an in-memory GitHub."""
from contextlib import redirect_stdout
from copy import deepcopy
from hashlib import sha256
import io
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from tools import publish_github as pub


VERSION = "2026.12.25.1200"
BASE = "a" * 40
COMMIT = "b" * 40
OTHER = "c" * 40


class FakeGitHub:
    """One release, with independent snapshots as returned by the GitHub API."""

    def __init__(self):
        self.main = BASE
        self.sources = {}
        self.release = None
        self.tag_sha = None
        self.writes = []
        self.uploads = []
        self.fail_second = False
        self.corrupt_digest = False

    def check_access(self):
        pass

    def head(self):
        return self.main

    def lookup(self, tag):
        if self.release and self.release["tag_name"] == tag:
            return deepcopy(self.release)
        return None

    def tag_target(self, tag):
        return self.tag_sha

    def sync_sources(self, parent, sources, version):
        if parent != self.main:
            raise AssertionError("unexpected commit parent")
        if self.sources != sources:
            self.writes.append("commit")
            self.sources = dict(sources)
            self.main = COMMIT
        return self.main

    def draft(self, tag, sha, version):
        self.writes.append("draft")
        if self.release:
            raise AssertionError("attempted to replace a release")
        self.release = {
            "id": 17, "tag_name": tag, "draft": True, "target_commitish": sha,
            "assets": [], "html_url": "https://example.invalid/releases/" + tag,
        }
        return deepcopy(self.release)

    def upload(self, tag, path):
        if not self.lookup(tag) or not self.release["draft"]:
            raise AssertionError("uploads require the matching draft")
        if self.fail_second and len(self.uploads) == 1:
            self.fail_second = False
            raise RuntimeError("simulated upload failure")
        self.writes.append("upload")
        self.uploads.append(path.name)
        content = path.read_bytes()
        digest = "0" * 64 if self.corrupt_digest else sha256(content).hexdigest()
        self.release["assets"].append({
            "name": path.name, "state": "uploaded", "size": len(content),
            "digest": "sha256:" + digest,
        })

    def finish(self, release_id):
        self.writes.append("finish")
        if release_id != self.release["id"] or not self.release["draft"]:
            raise AssertionError("unexpected draft ID or already published")
        self.tag_sha = self.release["target_commitish"]
        self.release["draft"] = False
        return deepcopy(self.release)


class PublishTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.client = FakeGitHub()
        self.state = {"head": BASE}
        self.saved = deepcopy(self.state)
        self.sources = {"README.md": b"# FlowIsland\n", "ubuntu/README.md": b"Ubuntu\n"}
        self.assets = {}
        sums = []
        for name in (
            f"FlowIsland-{VERSION}-windows-x64.zip", f"FlowIsland-{VERSION}-source.zip",
            f"flowisland_{VERSION}_all.deb", f"FlowIsland-{VERSION}-ubuntu.tar.gz",
        ):
            path = Path(folder.name) / name
            path.write_bytes(name.encode())
            self.assets[name] = path
            sums.append(f"{sha256(path.read_bytes()).hexdigest()}  {name}\n")
        manifest = Path(folder.name) / "SHA256SUMS.txt"
        manifest.write_bytes("".join(sums).encode())
        self.assets[manifest.name] = manifest

    def save(self):
        self.saved = deepcopy(self.state)

    def publish(self):
        self.state = deepcopy(self.saved)  # Each attempt starts from persisted state.
        with redirect_stdout(io.StringIO()):
            pub.publish(self.client, self.state, VERSION, self.sources, self.assets, self.save)

    def test_new_release(self):
        self.publish()
        self.assertEqual(self.saved["head"], COMMIT)
        self.assertEqual(self.client.sources, self.sources)
        self.assertIn(VERSION, self.client.release["tag_name"])
        self.assertEqual(self.client.tag_sha, COMMIT)
        self.assertFalse(self.client.release["draft"])
        self.assertCountEqual(self.client.uploads, self.assets.keys())
        self.assertEqual(self.client.writes, ["commit", "draft"] + ["upload"] * 5 + ["finish"])

    def test_retry_after_success_makes_no_writes(self):
        self.publish()
        prior = deepcopy(self.client.release)
        self.client.writes.clear()
        self.publish()
        self.assertEqual(self.client.writes, [])
        self.assertEqual(self.client.release, prior)

    def test_interrupted_upload_resumes_existing_draft(self):
        self.client.fail_second = True
        with self.assertRaises(RuntimeError):
            self.publish()
        self.assertTrue(self.client.release["draft"])
        self.assertEqual(len(self.client.uploads), 1)
        self.assertEqual(self.saved["head"], COMMIT)
        self.publish()
        self.assertFalse(self.client.release["draft"])
        self.assertCountEqual(self.client.uploads, self.assets.keys())
        self.assertEqual(self.client.writes.count("commit"), 1)
        self.assertEqual(self.client.writes.count("draft"), 1)
        self.assertEqual(self.client.writes.count("finish"), 1)

    def test_remote_head_conflict_does_not_overwrite(self):
        self.client.main = OTHER
        with self.assertRaises(RuntimeError):
            self.publish()
        self.assertEqual(self.client.writes, [])
        self.assertEqual(self.saved["head"], BASE)

    def test_draft_created_before_source_sync_is_not_adopted(self):
        with patch.object(self.client, "sync_sources", side_effect=RuntimeError("offline")):
            with self.assertRaisesRegex(RuntimeError, "offline"):
                self.publish()
        self.client.draft("v" + VERSION, BASE, VERSION)
        self.client.writes.clear()
        with self.assertRaisesRegex(RuntimeError, "Draft does not match"):
            self.publish()
        self.assertEqual(self.client.writes, [])

    def test_replaced_draft_is_not_adopted(self):
        self.client.fail_second = True
        with self.assertRaises(RuntimeError):
            self.publish()
        self.client.release["id"] += 1
        self.client.writes.clear()
        with self.assertRaisesRegex(RuntimeError, "Draft does not match"):
            self.publish()
        self.assertEqual(self.client.writes, [])

    def test_incomplete_placeholder_is_never_overwritten(self):
        self.client.fail_second = True
        with self.assertRaises(RuntimeError):
            self.publish()
        self.client.release["assets"][0]["state"] = "starter"
        self.client.writes.clear()
        with self.assertRaisesRegex(RuntimeError, "incomplete upload placeholder"):
            self.publish()
        self.assertEqual(self.client.writes, [])

    def test_wrong_digest_keeps_release_private(self):
        self.client.corrupt_digest = True
        with self.assertRaises(RuntimeError):
            self.publish()
        self.assertTrue(self.client.release["draft"])
        self.assertNotIn("finish", self.client.writes)

    def test_existing_tag_on_another_commit_is_rejected(self):
        self.client.tag_sha = OTHER
        with self.assertRaises(RuntimeError):
            self.publish()
        self.assertEqual(self.client.tag_sha, OTHER)
        self.assertIsNone(self.client.release)
        self.assertEqual(self.client.uploads, [])

    def test_lost_upload_response_does_not_duplicate_file(self):
        send = self.client.upload
        def drop_reply(tag, path):
            send(tag, path)
            raise RuntimeError("lost reply")
        self.client.upload = drop_reply
        self.publish()
        self.assertCountEqual(self.client.uploads, self.assets.keys())
        self.assertEqual(self.client.writes.count("finish"), 1)

    def test_lost_finish_response_resumes_without_new_release(self):
        finish = self.client.finish
        def drop_reply(rid):
            finish(rid)
            raise RuntimeError("lost response")
        self.client.finish = drop_reply
        with self.assertRaises(RuntimeError):
            self.publish()
        self.assertIn("pending", self.saved)
        self.client.writes.clear()
        self.publish()
        self.assertNotIn("pending", self.saved)
        self.assertFalse(self.client.writes)

    def test_recovery_respects_changed_manifest(self):
        self.client.fail_second = True
        with self.assertRaises(RuntimeError):
            self.publish()
        self.assets["SHA256SUMS.txt"].write_bytes(b"different files")
        self.client.writes.clear()
        with self.assertRaises(RuntimeError):
            self.publish()
        self.assertEqual(self.client.writes, [])

    def test_unchanged_sources_need_no_commit(self):
        self.client.sources = self.sources.copy()
        self.publish()
        self.assertNotIn("commit", self.client.writes)
        self.assertEqual(self.client.tag_sha, BASE)

    def test_account_and_repository_are_both_checked(self):
        with patch("shutil.which", return_value="gh"):
            client = pub.GitHub({"repo": "testuser/FlowIsland", "id": 1234}, self.save)
        client.api = lambda endpoint: {"login": "other"}
        with self.assertRaisesRegex(RuntimeError, "wrong account"):
            client.check_access()
        client.api = lambda endpoint: {"login": "testuser"} if endpoint == "user" else {"id": 55}
        with self.assertRaisesRegex(RuntimeError, "repository"):
            client.check_access()

    def test_git_tree_and_non_forced_ref_update(self):
        state = {"repo": "testuser/FlowIsland", "head": BASE}
        saved = []
        with patch("shutil.which", return_value="gh"):
            client = pub.GitHub(state, lambda: saved.append(deepcopy(state)))
        sources = {"说明.md": "内容\r\n".encode(), "image.png": b"\0\xA9", "same": b"same"}
        old = {"removed": b"text", "same": b"same"}
        def tree(files):
            return {"truncated": False, "tree": [
                {"type": "blob", "path": k, "sha": pub.git_blob(v), "mode": "100644"}
                for k, v in files.items()]}
        def api(path, payload=None, method="POST"):
            if path == "git/commits/" + BASE:
                return {"tree": {"sha": "old"}}
            if path == "git/trees/old?recursive=1":
                return tree(old)
            if path == "git/blobs":
                self.assertEqual(payload, {"encoding": "base64", "content": "AKk="})
                return {"sha": pub.git_blob(sources["image.png"])}
            if path == "git/trees":
                self.assertEqual(payload["base_tree"], "old")
                changes = {c["path"]: c for c in payload["tree"]}
                self.assertEqual(set(changes), {"说明.md", "image.png", "removed"})
                self.assertEqual(changes["说明.md"]["content"].encode(), sources["说明.md"])
                self.assertEqual(changes["image.png"]["sha"], pub.git_blob(sources["image.png"]))
                self.assertIsNone(changes["removed"]["sha"])
                return {"sha": "new"}
            if path == "git/trees/new?recursive=1":
                return tree(sources)
            if path == "git/commits":
                self.assertEqual(payload["parents"], [BASE])
                self.assertEqual(payload["tree"], "new")
                return {"sha": COMMIT}
            if path == "git/refs/heads/main":
                self.assertEqual(method, "PATCH")
                self.assertEqual(payload, {"sha": COMMIT, "force": False})
                self.assertEqual(saved[-1]["next_head"], COMMIT)
                return {"object": {"sha": COMMIT}}
            self.fail("Unexpected API path " + path)
        client.api = api
        self.assertEqual(client.sync_sources(BASE, sources, VERSION), COMMIT)
        self.assertNotIn("next_head", state)


if __name__ == "__main__":
    unittest.main()

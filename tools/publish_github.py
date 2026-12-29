"""Publish the verified local archive. Credentials stay with GitHub CLI."""
from __future__ import annotations

import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import time
from urllib.parse import quote
import zipfile

ROOT = Path(__file__).resolve().parents[1]
CONFIG = ROOT / ".flowisland-publish.json"
MANIFEST = ROOT / "tools/public-files.txt"


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def bundle(folder, version):
    """Read only the release snapshot, never the live source tree or build directory."""
    require(re.fullmatch(r"[0-9][0-9A-Za-z.+-]{0,59}", version) and
            not version.endswith(".") and ".." not in version, "Invalid GitHub release version")
    prefix = "FlowIsland-" + version
    names = [prefix + "-windows-x64.zip", prefix + "-source.zip",
             "flowisland_" + version + "_all.deb", prefix + "-ubuntu.tar.gz"]
    sums = folder / "SHA256SUMS.txt"
    files = {name: folder / name for name in names}
    require(set(folder.iterdir()) == {*files.values(), sums}, "Unexpected or missing release files")
    lines = sums.read_text(encoding="ascii").splitlines()
    expected = [digest(file) + "  " + name for name, file in files.items()]
    require(sorted(expected) == sorted(lines), "Release checksums do not match")
    files[sums.name] = sums
    allowed = MANIFEST.read_text(encoding="utf-8-sig").splitlines()
    with zipfile.ZipFile(files[names[1]]) as archive:
        paths = ["FlowIsland/" + f for f in allowed]
        paths.extend(["FlowIsland/build/FlowIsland.exe", "FlowIsland/build/FlowIsland-win-x64.zip"])
        require(sorted(archive.namelist()) == sorted(paths), "Source ZIP does not match the public file list")
        require(archive.read(paths[-1]) == files[names[0]].read_bytes(), "Windows ZIP mismatch")
        with zipfile.ZipFile(files[names[0]]) as win:
            require(win.namelist() == ["FlowIsland.exe"] and
                    win.read("FlowIsland.exe") == archive.read(paths[-2]), "Windows EXE mismatch")
        sources = {path: archive.read("FlowIsland/" + path) for path in allowed}
        require(sources["tools/public-files.txt"].decode("utf-8-sig").splitlines() == allowed,
                "Public file list has changed")
    return sources, files


def check_assets(release, files, complete):
    remote = {a["name"]: a for a in release["assets"]}
    require(len(remote) == len(release["assets"]) and remote.keys() <= files.keys(),
            "Unexpected assets in existing release")
    if complete:
        require(remote.keys() == files.keys(), "Release is missing assets")
    for name, item in remote.items():
        require(item["state"] != "starter",
                "GitHub has an incomplete upload placeholder. Check the draft before retrying: " + name)
        require(item["state"] == "uploaded" and item["size"] == files[name].stat().st_size and
                item.get("digest") == "sha256:" + digest(files[name]), "GitHub asset mismatch: " + name)
    return remote


def publish(client, state, version, sources, assets, save):
    tag = "v" + version
    client.check_access()
    current = client.head()
    if state.get("next_head") == current:
        state["head"] = state.pop("next_head")
        save()
    release = client.lookup(tag)
    tagged = client.tag_target(tag)
    job = {"tag": tag, "manifest": digest(assets["SHA256SUMS.txt"])}
    if release and not release["draft"]:
        check_assets(release, assets, True)
        require(tagged and tagged == release["target_commitish"], "Existing tag does not match release")
        if state.get("pending") == job:
            require(state.get("pending_commit") == tagged and
                    state.get("draft_id", release["id"]) == release["id"],
                    "Existing release does not match the pending source commit or draft")
            state.pop("pending")
            state.pop("pending_commit", None)
            state.pop("draft_id", None)
            save()
        return release["html_url"]
    require(not tagged, "Tag already exists, refusing to reuse " + tag)
    require(current == state["head"], "Remote main changed. Reconcile it locally before publishing.")
    if "pending" in state:
        require(state["pending"] == job, "Finish the pending release first: " + state["pending"]["tag"])
    else:
        require(not release, "Unrecognized GitHub draft. Refusing to change it.")
        state["pending"] = job
        save()

    if not release:
        require("draft_id" not in state, "Previously verified draft disappeared. Check GitHub before retrying.")
        current = client.sync_sources(current, sources, version)
        state["head"] = current
        state["pending_commit"] = current
        save()
        release = client.draft(tag, current, version)
    require(release["draft"] and release["tag_name"] == tag and
            release["target_commitish"] == current == state.get("pending_commit") and
            state.get("draft_id", release["id"]) == release["id"],
            "Draft does not match the tested source commit")
    state["draft_id"] = release["id"]
    save()
    existing = check_assets(release, assets, False)
    for name, path in assets.items():
        if name not in existing:
            print("Uploading", name, flush=True)
            try:
                client.upload(tag, path)
            except (RuntimeError, subprocess.TimeoutExpired):
                # If the connection dropped after GitHub accepted the file, don't upload it again.
                after = client.lookup(tag)
                if (not after or after["id"] != release["id"] or not after["draft"] or
                        name not in check_assets(after, assets, False)):
                    raise
    updated = client.lookup(tag)
    require(updated and updated["id"] == release["id"] and updated["draft"] and
            updated["target_commitish"] == current, "Draft changed while uploading")
    check_assets(updated, assets, True)
    require(client.head() == current and not client.tag_target(tag), "Remote changed while uploading")
    live = client.finish(updated["id"])
    require(not live["draft"] and live["tag_name"] == tag and client.tag_target(tag) == current,
            "Release/tag verification failed")
    check_assets(live, assets, True)
    state.pop("pending", None)
    state.pop("pending_commit", None)
    state.pop("draft_id", None)
    save()
    return live["html_url"]


def git_blob(data):
    return hashlib.sha1(b"blob " + str(len(data)).encode() + b"\0" + data, usedforsecurity=False).hexdigest()


class GitHub:
    def __init__(self, state, save):
        self.state, self.save = state, save
        self.repo = state["repo"]
        require(re.fullmatch(r"[a-zA-Z0-9-]+/FlowIsland", self.repo), "Invalid repository name")
        local = ROOT / "build/github-cli/gh.exe"
        self.gh = str(local) if local.is_file() else shutil.which("gh")
        require(self.gh, "GitHub CLI is required to publish")
        self.env = dict(os.environ, GH_HOST="github.com", GH_PROMPT_DISABLED="1",
                        GH_NO_UPDATE_NOTIFIER="1", GH_NO_EXTENSION_UPDATE_NOTIFIER="1", NO_COLOR="1")
        self.env.pop("GH_DEBUG", None)
        self.env["GODEBUG"] = "http2client=0"

    def run(self, *args, data=None):
        # Never put credentials, source text or release notes on a command line.
        result = subprocess.run([self.gh, *args], input=data, capture_output=True,
                                cwd=ROOT, env=self.env, timeout=180)
        if result.returncode:
            message = result.stderr.decode("utf-8", "replace").strip()
            raise RuntimeError("gh " + args[0] + " failed: " + message[-400:])
        return result.stdout

    def api(self, endpoint, payload=None, method="POST"):
        url = endpoint if endpoint == "user" else "repos/" + self.repo + "/" + endpoint
        if payload is None:
            # An idempotent read is safe to retry on a dropped connection.
            for attempt in range(3):
                try:
                    return json.loads(self.run("api", url.rstrip("/")))
                except RuntimeError as e:
                    if attempt == 2 or not re.search("EOF|timeout|reset|502|503|504", str(e), re.I):
                        raise
                    time.sleep(1 + attempt)
        return json.loads(self.run("api", url, "--method", method, "--input", "-",
                                   data=json.dumps(payload, ensure_ascii=False).encode("utf-8")))

    def check_access(self):
        try:
            user = self.api("user")
        except RuntimeError as exc:
            if "401" in str(exc) or "gh auth login" in str(exc):
                raise RuntimeError("GitHub CLI login required. Run: " + self.gh +
                                   " auth login --hostname github.com --web --git-protocol https --skip-ssh-key") from exc
            raise
        require(user["login"].lower() == self.repo.split("/")[0].lower(),
                "GitHub CLI is signed into the wrong account")
        repo = self.api("")
        require(repo["id"] == self.state["id"] and repo["full_name"] == self.repo and
                repo["permissions"]["push"] and repo["default_branch"] == "main" and not repo["archived"],
                "Unexpected GitHub repository or insufficient access")

    def head(self):
        return self.api("git/ref/heads/main")["object"]["sha"]

    def lookup(self, tag):
        page = 1
        while True:
            rows = self.api("releases?per_page=100&page=" + str(page))
            found = [r for r in rows if r["tag_name"] == tag]
            require(len(found) <= 1, "Duplicate release tag")
            if found or len(rows) < 100:
                return found[0] if found else None
            page += 1

    def tag_target(self, tag):
        refs = self.api("git/matching-refs/tags/" + quote(tag, safe=""))
        return next((r["object"]["sha"] for r in refs if r["ref"] == "refs/tags/" + tag), None)

    def tree(self, sha):
        result = self.api("git/trees/" + sha + "?recursive=1")
        require(not result["truncated"], "Incomplete repository file list")
        return {e["path"]: (e["mode"], e["sha"]) for e in result["tree"] if e["type"] != "tree"}

    def sync_sources(self, parent, sources, version):
        expected = {name: ("100644", git_blob(data)) for name, data in sources.items()}
        base = self.api("git/commits/" + parent)["tree"]["sha"]
        previous = self.tree(base)
        if previous == expected:
            return parent
        changes = []
        for path, (mode, sha) in expected.items():
            if previous.get(path) == (mode, sha):
                continue
            data = sources[path]
            item = dict(path=path, mode=mode, type="blob")
            if b"\0" in data or path.endswith((".pdf", ".png", ".ico")):
                blob = self.api("git/blobs", dict(encoding="base64", content=base64.b64encode(data).decode()))
                require(blob["sha"] == sha, "Upload mismatch: " + path)
                item["sha"] = sha
            else:
                item["content"] = data.decode("utf-8")
            changes.append(item)
        for path in previous.keys() - expected.keys():
            changes.append(dict(path=path, mode="100644", type="blob", sha=None))
        tree = self.api("git/trees", {"base_tree": base, "tree": changes})["sha"]
        require(self.tree(tree) == expected, "Uploaded Git tree differs from release snapshot")
        commit = self.api("git/commits", dict(message="FlowIsland v" + version,
                                             tree=tree, parents=[parent]))["sha"]
        # Remember the exact prospective ref before PATCH, including a lost response after success.
        self.state["next_head"] = commit
        self.save()
        result = self.api("git/refs/heads/main", {"sha": commit, "force": False}, "PATCH")
        require(result["object"]["sha"] == commit, "Remote main did not advance as expected")
        self.state.pop("next_head")
        return commit

    def draft(self, tag, sha, version):
        notes = (
            "## 下载与安装\n\n"
            f"- **Windows x64**　下载 `FlowIsland-{version}-windows-x64.zip`，解压后双击 `FlowIsland.exe`。\n"
            f"- **Ubuntu**　下载 `flowisland_{version}_all.deb`，在下载目录执行 `sudo apt install ./flowisland_{version}_all.deb`。\n"
            f"- **Ubuntu 便携版**　下载 `FlowIsland-{version}-ubuntu.tar.gz`，按 [Ubuntu 说明]"
            f"(https://github.com/{self.repo}/blob/{tag}/ubuntu/README.md) 安装依赖后解压运行。\n\n"
            f"[功能与截图](https://github.com/{self.repo}/tree/{tag}#readme) · "
            f"[源码包](https://github.com/{self.repo}/releases/download/{tag}/FlowIsland-{version}-source.zip)\n\n"
            "附件 SHA256SUMS.txt 可用于校验下载的文件。"
        )
        return self.api("releases", dict(tag_name=tag, target_commitish=sha, draft=True,
                                         name="FlowIsland " + tag + " · Windows 与 Ubuntu", body=notes))

    def upload(self, tag, path):
        self.run("release", "upload", tag, str(path.resolve()), "--repo", self.repo)

    def finish(self, release_id):
        return self.api("releases/" + str(release_id), {"draft": False, "make_latest": "true"}, "PATCH")

    def login_if_needed(self):
        # Only the interactive packager can start the official browser sign-in flow.
        if not sys.stdin.isatty() or self.env.get("GH_TOKEN") or self.env.get("GITHUB_TOKEN"):
            return
        status = subprocess.run([self.gh, "auth", "status", "--hostname", "github.com"],
                                env=self.env, capture_output=True, timeout=90)
        if status.returncode and b"not logged" in status.stdout + status.stderr:
            print("Sign in with GitHub CLI for", self.repo, flush=True)
            code = subprocess.call([self.gh, "auth", "login", "--hostname", "github.com",
                                    "--web", "--git-protocol", "https", "--skip-ssh-key"], env=self.env)
            require(code == 0, "GitHub CLI login incomplete")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("folder", type=Path)
    parser.add_argument("version")
    parser.add_argument("--validate-only", action="store_true")
    parser.add_argument("--check-remote", action="store_true")
    args = parser.parse_args()
    sources, files = bundle(args.folder.resolve(), args.version)
    print("Verified %d source files and %d release assets" % (len(sources), len(files)), flush=True)
    if args.validate_only:
        return
    require(CONFIG.is_file(), "No publisher configured in this checkout")
    state = json.loads(CONFIG.read_text(encoding="utf-8-sig"))

    def save():
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=ROOT, delete=False,
                                         prefix=".flowisland-publish-") as out:
            json.dump(state, out, indent=2)
        os.replace(out.name, CONFIG)

    client = GitHub(state, save)
    if args.check_remote:
        client.check_access()
        require(client.head() == state["head"], "Unexpected remote commit")
        print("Verified GitHub write access and main for " + client.repo)
        return
    client.login_if_needed()
    url = publish(client, state, args.version, sources, files, save)
    print("Published and verified: " + url)


if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, OSError, ValueError, KeyError, zipfile.BadZipFile, subprocess.TimeoutExpired) as exc:
        sys.exit("GitHub release failed: " + str(exc))

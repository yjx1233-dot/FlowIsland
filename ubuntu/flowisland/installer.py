"""Optional, user-initiated installation of the Linux Antigravity CLI."""

import gzip
import hashlib
import http.client
import json
import os
from pathlib import Path
import platform
import re
import tarfile
import tempfile
from threading import Event
from typing import Callable
import urllib.error
import urllib.request

from . import quota


# Manifest locations from Google's Unix bootstrapper. We never run that script.
_MANIFEST = "https://antigravity-cli-auto-updater-974169037036.us-central1.run.app/manifests/"
_BUCKET = "https://storage.googleapis.com/antigravity-public/antigravity-cli/"
# Linux manifest suffix, Storage directory suffix, archive suffix, ELF e_machine.
_ARCH = {"amd64": ("x64", "x64", 62), "arm64": ("arm", "arm64", 183)}
_ARCHIVE_RANGE = (16 << 20, 384 << 20)
_BINARY_RANGE = (32 << 20, 768 << 20)
_INVALID = "官方安装包格式异常，已停止安装"
_MANIFEST_ERROR = "官方版本信息异常，已停止安装"
_CONFLICT = "已有同名文件，未覆盖。请检查组件目录"


class InstallError(Exception):
    """Safe, user-facing status without URLs or response details."""


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        raise InstallError("官方下载地址发生重定向，已停止安装")


def _open(url):
    request = urllib.request.Request(url, headers={"User-Agent": "FlowIsland/Ubuntu",
                                                  "Accept-Encoding": "identity"})
    response = urllib.request.build_opener(_NoRedirect()).open(request, timeout=30)
    if (response.status != 200 or response.geturl() != url
            or response.headers.get("Content-Encoding", "identity") != "identity"):
        response.close()
        raise InstallError("官方下载响应异常，已停止安装")
    return response


def _release(arch):
    folder, suffix, _ = _ARCH[arch]
    with _open(f"{_MANIFEST}linux_{arch}.json") as reply:
        raw = reply.read(65537)
    if len(raw) > 65536:
        raise InstallError(_MANIFEST_ERROR)
    try:
        data = json.loads(raw)
        version, url, digest = data["version"], data["url"], data["sha512"]
        if not re.fullmatch(r"[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}", version):
            raise InstallError(_MANIFEST_ERROR)
        pattern = (re.escape(_BUCKET + version) + r"-[0-9]{1,24}/"
                   + re.escape(f"linux-{folder}/cli_linux_{suffix}.tar.gz"))
        if not re.fullmatch(pattern, url) or not re.fullmatch(r"[0-9a-fA-F]{128}", digest):
            raise InstallError(_MANIFEST_ERROR)
        return url, digest.lower()
    except (KeyError, TypeError, ValueError, RecursionError):
        raise InstallError(_MANIFEST_ERROR) from None


def _check(cancel):
    if cancel.is_set():
        raise InstallError("已取消安装")


def _copy(source, target, size, cancel, progress, start, end, digest=None):
    total, previous = 0, start
    while total < size:
        _check(cancel)
        block = source.read(min(size - total, 256 * 1024))
        if not block:
            raise InstallError("安装包不完整，请重新下载")
        total += len(block)
        if digest is not None:
            digest.update(block)
        target.write(block)
        percent = start + (end - start) * total // size
        if percent != previous:
            progress(percent)
            previous = percent
    _check(cancel)


def _download(url, checksum, payload, cancel, progress):
    digest = hashlib.sha512()
    with _open(url) as reply:
        size = reply.headers.get("Content-Length", "")
        if not re.fullmatch(r"[0-9]{1,10}", size) or not _ARCHIVE_RANGE[0] <= int(size) <= _ARCHIVE_RANGE[1]:
            raise InstallError("官方下载大小异常，已停止安装")
        _copy(reply, payload, int(size), cancel, progress, 1, 88, digest)
        if reply.read(1) or digest.hexdigest() != checksum:
            raise InstallError("安装包校验失败，请重新下载")


def _unpack(payload, binary, machine, cancel, progress):
    # The two official tarballs start with the regular file "antigravity".
    # Read exactly that member, never applying paths, symlinks or modes from tar.
    payload.seek(0)
    with gzip.GzipFile(fileobj=payload) as archive:
        entry = tarfile.TarInfo.frombuf(archive.read(512), "utf-8", "strict")
        if (entry.name != "antigravity" or entry.type not in (tarfile.REGTYPE, tarfile.AREGTYPE)
                or not _BINARY_RANGE[0] <= entry.size <= _BINARY_RANGE[1]):
            raise InstallError(_INVALID)
        header = archive.read(20)
        if (header[:7] != b"\x7fELF\x02\x01\x01"
                or int.from_bytes(header[18:20], "little") != machine):
            raise InstallError("安装包与当前系统架构不匹配")
        with binary.open("xb") as target:
            target.write(header)
            _copy(archive, target, entry.size - len(header), cancel, progress, 88, 99)
            target.flush()
            os.fsync(target.fileno())


def install_agy(cancel: Event, progress: Callable[[int], None]) -> str:
    """Blocking call for an explicit install action. No sudo, PATH changes or login."""
    try:
        _check(cancel)
        progress(0)
        existing = quota.discover("agy")
        if existing:
            progress(100)
            return existing
        arch = {"x86_64": "amd64", "amd64": "amd64", "arm64": "arm64",
                "aarch64": "arm64"}.get(platform.machine().lower())
        if platform.system() != "Linux" or arch is None:
            raise InstallError("目前仅支持 Linux x86-64 和 ARM64")
        tools = Path.home().resolve() / ".local/share/flowisland/tools"
        destination = tools / "agy"
        if tools.resolve() != tools or os.path.lexists(destination):
            raise InstallError(_CONFLICT)
        _check(cancel)
        url, checksum = _release(arch)
        progress(1)
        _check(cancel)
        tools.mkdir(parents=True, exist_ok=True, mode=0o700)
        with tempfile.TemporaryDirectory(dir=tools, prefix=".agy-") as stage:
            binary = Path(stage) / "agy"
            with tempfile.TemporaryFile(dir=stage) as payload:
                _download(url, checksum, payload, cancel, progress)
                _check(cancel)
                _unpack(payload, binary, _ARCH[arch][2], cancel, progress)
            _check(cancel)
            binary.chmod(0o700)
            # Publish atomically without replacing a file created during download.
            os.link(binary, destination)
        progress(100)
        return str(destination)
    except InstallError:
        raise
    except FileExistsError:
        raise InstallError(_CONFLICT) from None
    except PermissionError:
        raise InstallError("无法写入组件目录，请检查权限") from None
    except (urllib.error.URLError, http.client.HTTPException, TimeoutError, ConnectionError):
        raise InstallError("下载失败，请检查网络或代理后重试") from None
    except (tarfile.TarError, gzip.BadGzipFile, EOFError, UnicodeError):
        raise InstallError(_INVALID) from None
    except OSError:
        raise InstallError("组件安装失败，请检查磁盘空间和目录权限") from None
    except Exception:
        raise InstallError("组件安装失败，请稍后重试") from None

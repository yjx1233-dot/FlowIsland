"""Build and verify FlowIsland's platform-independent Ubuntu archives."""
from __future__ import annotations

import argparse
import ast
import gzip
import hashlib
import io
from pathlib import Path, PurePosixPath
import re
import tarfile
import tempfile
import xml.etree.ElementTree as ET
import zlib


HERE = Path(__file__).resolve().parent
AR_MAGIC = b"!<arch>\n"
REQUIRED = {"__init__.py", "__main__.py", "ui.py", "quota.py", "system.py"}
PYTHON = 'exec /usr/bin/python3 -E -s -B -m flowisland "$@"\n'
LAUNCHER = "#!/bin/sh\nset -eu\ncd /usr/lib/flowisland\n" + PYTHON
PORTABLE = """#!/bin/sh
set -eu
script=$(readlink -f -- "$0")
cd "$(dirname -- "$script")/lib"
""" + PYTHON
DESKTOP = """[Desktop Entry]
Type=Application
Name=FlowIsland
Name[zh_CN]=FlowIsland 灵动岛
Comment=Monitor quotas, media playback and system resources
Comment[zh_CN]=查看账户额度、媒体播放和系统资源
Exec=flowisland
Icon=flowisland
Terminal=false
Categories=Utility;Monitor;
StartupWMClass=FlowIsland
Actions=Overview;Quotas;Hardware;

[Desktop Action Overview]
Name=Overview
Name[zh_CN]=打开总览
Exec=flowisland --home

[Desktop Action Quotas]
Name=Account quotas
Name[zh_CN]=查看额度
Exec=flowisland --quota

[Desktop Action Hardware]
Name=Hardware monitor
Name[zh_CN]=硬件监控
Exec=flowisland --hardware
"""

# A None payload is a directory. Paths are always POSIX, even on a Windows host.
Tree = dict[str, tuple[int, bytes | None]]


def add(tree: Tree, name: str, data: bytes, mode: int = 0o644) -> None:
    path = PurePosixPath(name)
    if (path.is_absolute() or ".." in path.parts or "\\" in name
            or name != path.as_posix() or name == "." or name in tree):
        raise ValueError(f"Invalid or duplicate archive path: {name!r}")
    for parent in reversed(path.parents):
        if parent != PurePosixPath("."):
            if tree.setdefault(str(parent), (0o755, None))[1] is not None:
                raise ValueError(f"Parent is a file: {parent}")
    tree[name] = (mode, data)


def source(path: Path) -> bytes:
    if path.is_symlink() or not path.is_file():
        raise ValueError(f"Expected a regular source file: {path}")
    return path.read_text(encoding="utf-8-sig").encode("utf-8")


def manifests(root: Path, version: str) -> tuple[Tree, Tree, Tree]:
    if not re.fullmatch(r"[0-9][0-9A-Za-z.+~]*(?:-[0-9A-Za-z.+~]+)?", version) or len(version) > 60:
        raise ValueError("Invalid release version")
    lib = root / "flowisland"
    if lib.is_symlink() or not lib.is_dir():
        raise ValueError(f"Missing package directory: {lib}")
    modules = {p.name for p in lib.iterdir() if re.fullmatch(r"[A-Za-z_]\w*\.py", p.name)}
    if not REQUIRED.issubset(modules):
        raise ValueError(f"Missing modules: {sorted(REQUIRED - modules)}")
    data: Tree = {}
    portable: Tree = {}
    for name in sorted(modules | {"icon.svg"}):
        content = source(lib / name)
        if name.endswith(".py"):
            ast.parse(content, filename=name, feature_version=(3, 10))
        elif ET.fromstring(content).tag.split("}")[-1] != "svg":
            raise ValueError("Invalid SVG icon")
        else:
            add(data, "usr/share/icons/hicolor/scalable/apps/flowisland.svg", content)
        add(data, "usr/lib/flowisland/flowisland/" + name, content)
        add(portable, "FlowIsland/lib/flowisland/" + name, content)
    if "pet_animation.py" in modules:
        # Only the checked-in sprite atlas and its frame table.
        for name in ("pets/spider-duo.png", "pets/spider-duo.txt"):
            path = lib / name
            if path.parent.is_symlink() or path.is_symlink() or not path.is_file():
                raise ValueError(f"Missing pet artwork: {name}")
            content = path.read_bytes()
            add(data, "usr/lib/flowisland/flowisland/" + name, content)
            add(portable, "FlowIsland/lib/flowisland/" + name, content)
    add(data, "usr/bin/flowisland", LAUNCHER.encode(), 0o755)
    add(data, "usr/share/applications/flowisland.desktop", DESKTOP.encode())
    add(portable, "FlowIsland/flowisland", PORTABLE.encode(), 0o755)
    readme = source(root / "README.md")
    add(data, "usr/share/doc/flowisland/README.md", readme)
    add(portable, "FlowIsland/README.md", readme)
    for folder in (root, root.parent):
        license_file = next((folder / n for n in ("LICENSE", "LICENSE.txt", "LICENSE.md")
                             if (folder / n).is_file()), None)
        if license_file:
            license_data = source(license_file)
            add(data, "usr/share/doc/flowisland/copyright", license_data)
            add(portable, "FlowIsland/" + license_file.name, license_data)
            break
    size = sum(1 if body is None else (len(body) + 1023) // 1024 for _, body in data.values())
    control: Tree = {}
    add(control, "control", f"""Package: flowisland
Version: {version}
Architecture: all
Section: utils
Priority: optional
Maintainer: FlowIsland local builds <noreply@flowisland.invalid>
Installed-Size: {size}
Depends: python3 (>= 3.10), python3-pyqt6, libqt6svg6
Recommends: playerctl, pulseaudio-utils, fonts-noto-cjk, xwayland, x11-utils, pciutils
Description: Floating quota and system monitor
 FlowIsland displays account usage, hardware readings and media controls.
""".encode())
    return control, data, portable


def tar_bytes(files: Tree, prefix: str) -> bytes:
    out = io.BytesIO()
    with tarfile.open(fileobj=out, mode="w", format=tarfile.USTAR_FORMAT) as archive:
        for name, (mode, content) in sorted(files.items()):
            info = tarfile.TarInfo(prefix + name)
            info.mode = mode
            info.uid = info.gid = info.mtime = 0
            info.uname = info.gname = "root"
            if content is None:
                info.type = tarfile.DIRTYPE
                archive.addfile(info)
            else:
                info.size = len(content)
                archive.addfile(info, io.BytesIO(content))
    return out.getvalue()


def pack_tar(files: Tree, prefix: str) -> bytes:
    out = io.BytesIO()
    with gzip.GzipFile(filename="", fileobj=out, mode="wb", compresslevel=9, mtime=0) as gz:
        gz.write(tar_bytes(files, prefix))
    return out.getvalue()


def ar_header(name: str, size: int) -> bytes:
    return f"{name:<16}{0:<12}{0:<6}{0:<6}{'100644':<8}{size:<10}`\n".encode("ascii")


def deb_bytes(control: Tree, data: Tree) -> bytes:
    out = bytearray(AR_MAGIC)
    for name, body in (("debian-binary", b"2.0\n"),
                       ("control.tar.gz", pack_tar(control, "./")),
                       ("data.tar.gz", pack_tar(data, "./"))):
        out.extend(ar_header(name, len(body)))
        out.extend(body)
        if len(body) % 2:
            out.extend(b"\n")
    return bytes(out)


def verify_tar(raw: bytes, files: Tree, prefix: str) -> None:
    # Compare the uncompressed stream, independent of the host zlib version.
    # Includes all metadata, the complete file allowlist and the end padding.
    expected = tar_bytes(files, prefix)
    # Do not accept a private host filename, extra member or trailer in gzip.
    if raw[:8] != b"\x1f\x8b\x08\0\0\0\0\0":
        raise ValueError("Unexpected gzip header")
    gz = zlib.decompressobj(16 + zlib.MAX_WBITS)
    try:
        actual = gz.decompress(raw, len(expected) + 1)
    except zlib.error as exc:
        raise ValueError("Invalid gzip stream") from exc
    if actual != expected or not gz.eof or gz.unused_data:
        raise ValueError("Archive content, metadata or trailer mismatch")
    with tarfile.open(fileobj=io.BytesIO(actual), mode="r:") as archive:
        members = archive.getmembers()
        if [m.name for m in members] != [prefix + path for path in sorted(files)]:
            raise ValueError("Unexpected paths or duplicate archive members")
        for entry in members:
            mode, body = files[entry.name[len(prefix):]]
            if (entry.mode != mode or entry.uid or entry.gid or entry.mtime
                    or not (entry.isdir() if body is None else entry.isreg())):
                raise ValueError(f"Incorrect metadata for {entry.name}")


def verify_deb(raw: bytes, control: Tree, data: Tree) -> None:
    stream = io.BytesIO(raw)
    if stream.read(8) != AR_MAGIC:
        raise ValueError("Not a Debian archive")
    for name, files in (("debian-binary", None), ("control.tar.gz", control), ("data.tar.gz", data)):
        header = stream.read(60)
        size = int(header[48:58])
        if size < 0 or header != ar_header(name, size):
            raise ValueError(f"Invalid ar header for {name}")
        body = stream.read(size)
        if len(body) != size or (size % 2 and stream.read(1) != b"\n"):
            raise ValueError(f"Truncated ar member or invalid padding for {name}")
        if files is None:
            if body != b"2.0\n":
                raise ValueError("Unexpected debian-binary")
        else:
            verify_tar(body, files, "./")
    if stream.read(1):
        raise ValueError("Extra data after Debian archive")


def package(root: Path, version: str, out: Path, verify_only: bool = False) -> tuple[Path, Path]:
    control, data, portable = manifests(root, version)
    deb = out / f"flowisland_{version}_all.deb"
    tar = out / f"FlowIsland-{version}-ubuntu.tar.gz"
    if verify_only:
        verify_deb(deb.read_bytes(), control, data)
        verify_tar(tar.read_bytes(), portable, "")
    else:
        out.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=out) as temp:
            staged_deb, staged_tar = Path(temp) / deb.name, Path(temp) / tar.name
            staged_deb.write_bytes(deb_bytes(control, data))
            staged_tar.write_bytes(pack_tar(portable, ""))
            verify_deb(staged_deb.read_bytes(), control, data)
            verify_tar(staged_tar.read_bytes(), portable, "")
            staged_deb.replace(deb)
            staged_tar.replace(tar)
    return deb, tar


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", required=True, help="Debian release version")
    parser.add_argument("--out", required=True, type=Path, help="release directory")
    parser.add_argument("--verify-only", action="store_true", help="verify existing packages against source")
    args = parser.parse_args()
    for item in package(HERE, args.version, args.out, args.verify_only):
        print(f"{hashlib.sha256(item.read_bytes()).hexdigest()}  {item.name}")


if __name__ == "__main__":
    main()

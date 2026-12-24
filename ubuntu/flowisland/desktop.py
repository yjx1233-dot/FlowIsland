"""Small X11 and user-session integrations. No desktop changes on import."""

import os
from pathlib import Path
import re
import stat
import subprocess
import tempfile


def _xprop(*args):
    try:
        result = subprocess.run(
            ["xprop", *args], timeout=0.5, stdin=subprocess.DEVNULL,
            stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
            env={**os.environ, "LC_ALL": "C"}, encoding="ascii", errors="replace",
        )
    except (OSError, subprocess.TimeoutExpired):
        return ""
    return result.stdout.strip() if result.returncode == 0 else ""


def is_fullscreen() -> bool:
    """Only query EWMH's active window ID and state atoms. Wayland may hide them."""
    if not os.environ.get("DISPLAY"):
        return False
    active = _xprop("-root", "_NET_ACTIVE_WINDOW")
    match = re.fullmatch(
        r"_NET_ACTIVE_WINDOW(?:\(WINDOW\))?\s*[:=]\s*(?:window id #\s*)?(0x[0-9a-fA-F]{1,8})",
        active,
    )
    if not match or int(match[1], 16) == 0:
        return False
    state = _xprop("-id", match[1], "_NET_WM_STATE")
    atoms = {part.strip() for part in state.partition("=")[2].split(",")}
    return "_NET_WM_STATE_FULLSCREEN" in atoms and "_NET_WM_STATE_HIDDEN" not in atoms


_MARKER = "X-FlowIsland-Autostart=true"


def _entry_path():
    base = Path(os.environ.get("XDG_CONFIG_HOME", ""))
    if not base.is_absolute():
        base = Path.home() / ".config"
    return base / "autostart" / "flowisland.desktop"


def _launcher():
    root = Path(__file__).resolve().parents[1]
    if root.name == "lib":  # Portable FlowIsland/lib/flowisland/desktop.py
        path = root.parent / "flowisland"
    elif root.name == "flowisland" and root.parent.name == "lib":  # /usr/lib/flowisland
        path = root.parents[1] / "bin" / "flowisland"
    else:
        raise OSError("请从已安装的 FlowIsland 或解压后的便携版设置登录自启。")
    if not path.is_file() or not os.access(path, os.X_OK):
        raise OSError("未找到可运行的 FlowIsland 启动器。")
    return path


def _quoted_exec(path):
    # Desktop Entry Spec: escape quoted arguments, then escape the entire
    # value for the key file. A literal percent must survive field expansion.
    value = str(path)
    if "=" in value or any(ord(ch) < 32 for ch in value):
        raise OSError("登录自启不支持路径中的等号和控制字符，请移动便携版。")
    value = "".join("\\" + ch if ch in '\\"$`' else ch for ch in value)
    return '"' + value.replace("\\", "\\\\").replace("%", "%%") + '"'


def _entry():
    return (
        "[Desktop Entry]\nType=Application\nName=FlowIsland\n"
        f"{_MARKER}\nExec={_quoted_exec(_launcher())}\n"
        "Terminal=false\nX-GNOME-Autostart-enabled=true\n"
    ).encode("utf-8")


def _existing(path):
    try:
        info = path.lstat()
    except FileNotFoundError:
        return None
    if stat.S_ISREG(info.st_mode) and info.st_size <= 65536:
        content = path.read_bytes()
        if content.startswith(b"[Desktop Entry]\n") and _MARKER.encode() in content.splitlines():
            return content
    raise OSError("已有同名自启文件或链接，为保留原配置，未进行修改。")


def autostart_enabled() -> bool:
    try:
        content = _existing(_entry_path())
        return content is not None and content == _entry()
    except OSError:
        return False


def set_autostart(enabled: bool) -> None:
    """Manage only the explicitly tagged per-user file, leaving manual entries alone."""
    path = _entry_path()
    existing = _existing(path)
    if not enabled:
        if existing is not None:
            path.unlink()
        return
    content = _entry()
    if existing == content:
        return
    path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    descriptor, filename = tempfile.mkstemp(dir=path.parent, prefix=".flowisland-")
    temp = Path(filename)
    try:
        with os.fdopen(descriptor, "wb") as stream:
            stream.write(content)
        if existing is None:
            # Do not replace another application's entry if it appeared during creation.
            os.link(temp, path)
        elif _existing(path) == existing:
            temp.replace(path)
        else:
            raise OSError("自启配置已发生变化，请重新检查。")
    finally:
        temp.unlink(missing_ok=True)

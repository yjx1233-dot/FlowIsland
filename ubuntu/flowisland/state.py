"""Per-user settings. No token, quota, track or sensor history is written here."""
from __future__ import annotations

import json
import os
from pathlib import Path
import tempfile
import time

PROVIDERS = {"codex": "Codex", "agy": "Antigravity"}
MODES = {"music": "音乐", "cpu": "CPU", "ram": "内存", "gpu": "GPU", "clock": "时钟"}
POSITIONS = {"center": "居中", "left": "偏左", "right": "偏右", "float": "浮动"}
THEMES = {"glass": "流光玻璃", "dark": "极简黑", "neon": "霓虹青"}
PETS = {"spider-duo": "双人蜘蛛侠"}
PET_LEVELS = (60, 80, 100, 120, 140)
PET_LEVEL_NAMES = {"pet_size": "大小", "pet_speed": "移动速度", "pet_frequency": "动作频率"}
DEFAULTS = dict(codex=True, agy=True, codex_path="", agy_path="", mode="music",
                codex_label="", agy_label="",
                position="center", screen="", x=0.5, y=0.0, music=True, theme="glass",
                downloads=True, motion=True, fullscreen=True, pets=False, pet_id="spider-duo",
                pet_solo=False, pet_size=100, pet_speed=100, pet_frequency=100,
                pet_fullscreen=True, pet_eco=False)
CONFIG = Path(os.getenv("XDG_CONFIG_HOME") or Path.home() / ".config") / "flowisland"
CACHE = Path(os.getenv("XDG_CACHE_HOME") or Path.home() / ".cache") / "flowisland"


def write_json(path, data):
    path.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False, mode="w", encoding="utf-8") as tmp:
        try:
            json.dump(data, tmp, ensure_ascii=False, indent=2, allow_nan=False)
            tmp.close()
            os.replace(tmp.name, path)
        finally:
            tmp.close()
            Path(tmp.name).unlink(missing_ok=True)


def read_json(path):
    try:
        if path.stat().st_size > 65536:
            return {}
        result = json.loads(path.read_text(encoding="utf-8"))
        return result if isinstance(result, dict) else {}
    except (OSError, ValueError, RecursionError):
        return {}


class Settings(dict):
    def __init__(self, directory=None):
        self.file = (Path(directory) if directory is not None else CONFIG) / "settings.json"
        raw = read_json(self.file)
        super().__init__(DEFAULTS)
        for key, value in raw.items():
            if key in DEFAULTS and type(value) is type(DEFAULTS[key]):
                if key in ("x", "y") and not 0 <= value <= 1:
                    continue
                if key in PET_LEVEL_NAMES and value not in PET_LEVELS:
                    continue
                if isinstance(value, str) and ("\0" in value or len(value) > 4096):
                    continue
                self[key] = value
        for key, choices in (("mode", MODES), ("position", POSITIONS), ("theme", THEMES),
                             ("pet_id", PETS)):
            if self[key] not in choices:
                self[key] = DEFAULTS[key]
        # The detailed view is transient. Old profiles only contain "mode".
        self.compact_page = 0
        if isinstance(raw.get("modes"), list):
            self._plain_modes(raw["modes"])
        if isinstance(raw.get("quota_modes"), list):
            keys = [k for k in (*PROVIDERS, *MODES) if k in raw["quota_modes"]]
            if keys:
                self["quota_modes"] = keys
        for provider in PROVIDERS:
            key = provider + "_label"
            if not self[key].isprintable() or len(self[key]) > 128:
                self[key] = ""

    def enabled(self):
        return [k for k in PROVIDERS if self[k]]

    def save(self):
        write_json(self.file, self)

    def available(self):
        return (*self.enabled(), *MODES)

    def selected(self):
        enabled = tuple(self.enabled())
        if enabled:
            choices = self.get("quota_modes", PROVIDERS)
            return tuple(k for k in self.available() if k in choices) or enabled
        return tuple(self.get("modes", (self["mode"],)))

    def merged_pages(self):
        keys = self.selected()
        if len(keys) <= 5:
            return (keys,)
        split = sum(k in PROVIDERS or k == "music" for k in keys)
        return keys[:split], keys[split:]

    def visible_modes(self):
        pages = self.merged_pages()
        if self.compact_page < len(pages):
            return pages[self.compact_page]
        keys = self.selected()
        index = self.compact_page - len(pages)
        return (keys[index],) if index < len(keys) else pages[0]

    def _plain_modes(self, values):
        """Normalize order and keep a single-mode fallback for older builds."""
        keys = [key for key in MODES if key in values]
        if not keys:
            return False
        self["mode"] = keys[0]
        if len(keys) > 1:
            self["modes"] = keys
        else:
            self.pop("modes", None)
        return True

    def set_modes(self, values):
        if self.enabled():
            keys = [k for k in self.available() if k in values]
            if not keys:
                return False
            # Editing one source must not erase the other while detection is off.
            previous = self.get("quota_modes", PROVIDERS)
            hidden = [k for k in PROVIDERS if not self[k] and k in previous]
            self["quota_modes"] = [k for k in (*PROVIDERS, *MODES) if k in keys or k in hidden]
        elif not self._plain_modes(values):
            return False
        self.compact_page = 0
        return True

    def toggle_mode(self, key):
        if key not in self.available():
            return False
        return self.set_modes(set(self.selected()) ^ {key})

    def wheel_modes(self):
        keys = self.selected()
        return not self.enabled() or (len(keys) > 1 and any(k in MODES for k in keys))

    def cycle(self, step):
        """Return True only when scrolling changes the saved selection."""
        if not self.wheel_modes():
            return False
        keys = self.selected()
        if len(keys) > 1:
            count = len(self.merged_pages()) + len(keys)
            self.compact_page = (self.compact_page + step) % count
            return False
        all_modes = list(MODES)
        next_key = all_modes[(all_modes.index(keys[0]) + step) % len(all_modes)]
        return self.set_modes((next_key,))


def position(area, size, settings):
    """Anchor the centre of the compact island, then clamp each expanded view."""
    x, y, w, h = area
    width, height = size
    mode = settings["position"]
    if mode == "float":
        left, top = round(w * settings["x"] - width / 2), round(h * settings["y"])
    else:
        left = round(w * {"left": .25, "center": .5, "right": .75}[mode] - width / 2)
        top = 7
    return x + max(0, min(w - width, left)), y + max(0, min(h - height, top))


def progress(value, title):
    if not -1 <= value <= 100:
        raise ValueError("进度范围为 -1 至 100")
    write_json(CACHE / "progress.json", dict(value=value, title=title[:100], time=time.time()))


def job():
    data = read_json(CACHE / "progress.json")
    value, stamp = data.get("value"), data.get("time")
    if (type(value) is int and -1 <= value <= 100 and type(stamp) in (int, float)
            and isinstance(data.get("title"), str)
            and -1 <= time.time() - stamp <= (6 if value in (-1, 100) else 300)):
        return data
    return {}


def downloads(directory):
    suffixes = (".crdownload", ".part", ".download", ".aria2", ".partial")
    entries = []
    try:
        with os.scandir(directory) as files:
            for f in files:
                if not f.name.lower().endswith(suffixes) or not f.is_file(follow_symlinks=False):
                    continue
                try:
                    stat = f.stat(follow_symlinks=False)
                except OSError:
                    continue
                if 0 <= time.time() - stat.st_mtime < 300:
                    entries.append((stat.st_mtime, f.name.rsplit(".", 1)[0], stat.st_size))
    except OSError:
        return []
    return sorted(entries, reverse=True)[:20]

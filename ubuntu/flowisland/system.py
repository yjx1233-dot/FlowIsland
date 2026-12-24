"""Read-only Linux sensors and scoped MPRIS controls. Run on worker threads."""

import csv
import math
import os
from pathlib import Path
import re
import subprocess


def _run(*args, timeout=1.2):
    """None indicates an unavailable command/session. Controls can succeed silently."""
    try:
        done = subprocess.run(
            args, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
            stderr=subprocess.DEVNULL, timeout=timeout, check=False,
            env={**os.environ, "LC_ALL": "C.UTF-8"},
            encoding="utf-8", errors="replace",
        )
        return done.stdout if done.returncode == 0 else None
    except (OSError, subprocess.TimeoutExpired):
        return None


_PLAYER = re.compile(r"[A-Za-z0-9_][A-Za-z0-9_.-]{0,239}")
# Tabs and newlines occur in real track metadata. Use separate field and record
# delimiters and target the exact instance (including browser process suffix).
_FORMAT = "{{playerInstance}}\x1f{{playerName}}\x1f{{status}}\x1f{{title}}\x1f{{artist}}\x1e"


def media():
    output = _run("playerctl", "--all-players", "--ignore-player=playerctld",
                  "--format", _FORMAT, "metadata")
    paused = {}
    for record in (output or "").split("\x1e"):
        fields = record.strip("\r\n").split("\x1f")
        if len(fields) != 5:
            continue
        instance, name, status, title, artist = fields
        player = instance or name
        title = " ".join(title.split())[:512]
        if not _PLAYER.fullmatch(player) or not title or status not in ("Playing", "Paused"):
            continue
        item = dict(player=player, title=title, artist=" ".join(artist.split())[:512],
                    playing=status == "Playing")
        if item["playing"]:
            return item
        if not paused:
            paused = item
    return paused


def media_control(player, action):
    if (not isinstance(player, str) or not _PLAYER.fullmatch(player)
            or action not in ("previous", "play-pause", "next")):
        return False
    return _run("playerctl", "--player=" + player, action) is not None


def _read(path):
    try:
        return path.read_text(encoding="utf-8", errors="replace").strip()
    except OSError:
        return ""


def _glob(path, pattern):
    try:
        return sorted(path.glob(pattern))
    except OSError:
        return []


def _number(text, ceiling=None):
    try:
        value = float(text)
        if math.isfinite(value) and value >= 0 and (ceiling is None or value <= ceiling):
            return value
    except (TypeError, ValueError, OverflowError):
        pass
    return None


def _integer(path):
    try:
        value = int(_read(path))
        return value if value >= 0 else None
    except ValueError:
        return None


def _temperature(path):
    value = _integer(path)
    return value / 1000 if value and 0 < value <= 150000 else None


def _cpu_temperature(sys):
    # Prefer the hottest Intel core and the measured AMD die over the fan
    # control value. Never treat an anonymous ACPI, storage or GPU zone as CPU.
    candidates = []
    for chip in _glob(sys / "class/hwmon", "hwmon*"):
        driver = _read(chip / "name").lower()
        if driver not in ("coretemp", "k10temp", "zenpower", "cpu_thermal", "x86_pkg_temp"):
            continue
        for sensor in _glob(chip, "temp*_input"):
            stem = sensor.name.removesuffix("_input")
            label = _read(chip / (stem + "_label")).lower()
            if _read(chip / (stem + "_fault")) == "1":
                continue
            if driver == "coretemp":
                rank = 4 if label.startswith("core ") else 3
            elif driver in ("k10temp", "zenpower"):
                rank = 4 if label == "tdie" else 3 if label.startswith("tccd") else 1
            else:
                rank = 2
            value = _temperature(sensor)
            if value is not None:
                candidates.append((rank, value))
    for zone in _glob(sys / "class/thermal", "thermal_zone*"):
        name = _read(zone / "type").lower().replace("-", "_")
        if name in ("x86_pkg_temp", "cpu", "cpu_thermal", "cpu_therm", "cpu_temp"):
            value = _temperature(zone / "temp")
            if value is not None:
                candidates.append((2, value))
    return max(candidates)[1] if candidates else None


def _cpu_name(proc):
    fields = {}
    for line in _read(proc / "cpuinfo").splitlines():
        key, sep, value = line.partition(":")
        if sep and value.strip():
            fields.setdefault(key.strip(), value.strip())
    return fields.get("model name") or fields.get("Hardware") or fields.get("Processor") or "CPU"


def _cpu_ticks(proc):
    try:
        with (proc / "stat").open(encoding="ascii", errors="replace") as stat:
            fields = stat.readline().split()
        # Guest time is already included in user and nice. Include iowait in idle.
        ticks = [int(v) for v in fields[1:9]]
        if len(ticks) >= 4 and fields[0] == "cpu" and min(ticks) >= 0:
            return sum(ticks), sum(ticks[3:5])
    except (OSError, ValueError):
        pass
    return None


def _memory(proc):
    values = {}
    for line in _read(proc / "meminfo").splitlines():
        match = re.fullmatch(r"(MemTotal|MemAvailable):\s+(\d+)\s+kB\s*", line)
        if match:
            values[match[1]] = int(match[2]) * 1024
    total = values.get("MemTotal") or None
    available = values.get("MemAvailable")
    if total is None or available is None or available > total:
        return None, total
    return total - available, total


def _power(sys):
    batteries, mains, statuses = [], [], []
    for device in _glob(sys / "class/power_supply", "*"):
        if _read(device / "scope") == "Device" or _read(device / "present") == "0":
            continue
        kind = _read(device / "type")
        if kind == "Battery":
            statuses.append(_read(device / "status"))
            percent = _number(_read(device / "capacity"), 100)
            if percent is not None:
                batteries.append(percent)
        elif kind == "Mains" or kind.startswith("USB"):
            online = _integer(device / "online")
            if online is not None:
                mains.append(online > 0)
    plugged = any(mains) if mains else None
    if plugged is None:
        if "Charging" in statuses:
            plugged = True
        elif "Discharging" in statuses:
            plugged = False
    return (round(sum(batteries) / len(batteries)) if batteries else None), plugged


def _volume():
    text = _run("wpctl", "get-volume", "@DEFAULT_AUDIO_SINK@", timeout=0.6) or ""
    match = re.search(r"Volume:\s+([0-9.]+)", text)
    level = _number(match[1], 100) if match else None
    if level is not None:
        return min(100, round(level * 100)), "[MUTED]" in text
    text = _run("pactl", "get-sink-volume", "@DEFAULT_SINK@", timeout=0.6) or ""
    match = re.search(r"(\d{1,3})%", text)
    if not match:
        return None, False
    status = _run("pactl", "get-sink-mute", "@DEFAULT_SINK@", timeout=0.6) or ""
    return min(int(match[1]), 100), "yes" in status.lower()


def _pci_address(value):
    # NVIDIA reports eight domain digits while Linux normally reports four.
    match = re.fullmatch(r"(?:0000)?([0-9a-f]{4}:[0-9a-f]{2}:[0-9a-f]{2}\.[0-7])", value.lower())
    return match[1] if match else ""


def _pci_names():
    devices = {}
    for line in (_run("lspci", "-D", "-nn") or "").splitlines():
        slot = _pci_address(line.partition(" ")[0])
        match = re.search(r"\[03[0-9a-fA-F]{2}\]: (.*?) \[[0-9a-fA-F]{4}:[0-9a-fA-F]{4}\]", line)
        if slot and match:
            devices[slot] = match[1]
    return devices


def _nvidia():
    query = "pci.bus_id,name,utilization.gpu,temperature.gpu,memory.used,memory.total"
    output = _run("nvidia-smi", "--query-gpu=" + query,
                  "--format=csv,noheader,nounits", timeout=2.0)
    cards = {}
    for line in (output or "").splitlines():
        try:
            row = next(csv.reader([line], skipinitialspace=True))
        except csv.Error:
            continue
        if len(row) != 6 or not _pci_address(row[0]):
            continue
        address, name, load, temp, used, total = row
        used, total = _number(used, 2**31), _number(total, 2**31)
        cards[_pci_address(address)] = dict(
            name=name or "NVIDIA GPU", percent=_number(load, 100), temp=_number(temp, 150),
            used=int(used * 2**20) if used is not None else None,
            total=int(total * 2**20) if total else None,
        )
    return cards


def _gpu_temperature(device):
    for sensor in _glob(device / "hwmon", "hwmon*/temp1_input"):
        value = _temperature(sensor)
        if value is not None:
            return value
    return None


class Sampler:
    """One instance per serial polling loop. The first CPU sample establishes a baseline."""

    def __init__(self, proc=Path("/proc"), sys=Path("/sys")):
        self.proc, self.sys = Path(proc), Path(sys)
        self._previous = None
        self._name = None
        self._pci = None

    def _graphics(self):
        devices = []
        for card in _glob(self.sys / "class/drm", "card[0-9]*"):
            if not re.fullmatch(r"card\d+", card.name):
                continue
            device = card / "device"
            vendor = _read(device / "vendor").lower()
            if not vendor:
                continue
            slot = next((s[14:] for s in _read(device / "uevent").splitlines()
                         if s.startswith("PCI_SLOT_NAME=")), "")
            sleeping = _read(device / "power/runtime_status") == "suspended"
            devices.append((device, vendor, _pci_address(slot), sleeping))

        # Avoid waking a suspended laptop GPU just to poll sensors.
        asleep = any(sleeping and vendor == "0x10de" for _, vendor, _, sleeping in devices)
        cards = {} if asleep else _nvidia()
        result = list(cards.values())
        vendors = {"0x1002": "AMD", "0x8086": "Intel", "0x10de": "NVIDIA"}
        for device, vendor, slot, sleeping in devices:
            if slot in cards:
                continue
            if self._pci is None:
                self._pci = _pci_names()
            name = _read(device / "product_name") or self._pci.get(slot)
            if not name:
                name = (vendors.get(vendor, "") + " GPU").strip()
            result.append(dict(
                name=name,
                percent=None if sleeping else _number(_read(device / "gpu_busy_percent"), 100),
                temp=None if sleeping else _gpu_temperature(device),
                used=None if sleeping else _integer(device / "mem_info_vram_used"),
                total=None if sleeping else (_integer(device / "mem_info_vram_total") or None),
            ))
        return result

    def _cpu_usage(self):
        previous, self._previous = self._previous, _cpu_ticks(self.proc)
        usage = None
        if previous and self._previous:
            elapsed = self._previous[0] - previous[0]
            idle = self._previous[1] - previous[1]
            if elapsed > 0 and 0 <= idle <= elapsed:
                usage = 100 * (elapsed - idle) / elapsed
        return usage

    def sample(self, compact=""):
        """A compact metric or tuple polls only those devices. An empty string requests all."""
        full = compact == ""
        wanted = (compact,) if isinstance(compact, str) else compact
        result = dict(cpu_name=None, cpu_percent=None, cpu_temp=None, ram_used=None,
                      ram_total=None, gpus=[], volume=None, muted=None, battery=None, plugged=None)
        if full or "cpu" in wanted:
            if self._name is None:
                self._name = _cpu_name(self.proc)
            result.update(cpu_name=self._name, cpu_percent=self._cpu_usage(),
                          cpu_temp=_cpu_temperature(self.sys))
        else:
            self._previous = None
        if full or "ram" in wanted:
            result["ram_used"], result["ram_total"] = _memory(self.proc)
        if full or "gpu" in wanted:
            result["gpus"] = self._graphics()
        if full:
            result["battery"], result["plugged"] = _power(self.sys)
            result["volume"], result["muted"] = _volume()
        return result

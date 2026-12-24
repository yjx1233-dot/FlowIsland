"""Query local CLI quota APIs. No account files or shell commands are used."""

import json
import os
import re
import signal
import subprocess
import time
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path
from queue import Empty, SimpleQueue
from threading import Event, Thread


_TIMEOUT = {"codex": 15, "agy": 25}
_CANCELLED = "已取消额度查询"
_TIMEOUT_HINT = "查询超时，请检查网络后重试"
_NO_DATA = "未返回有效额度，请确认账号和额度周期"
_FAILED = "额度查询失败，请检查工具路径和登录状态"
_DENIED = "访问被拒绝，请检查程序和账号权限"
_MAX_TIMESTAMP = 253402300799


def _number(value, maximum):
    return type(value) in (int, float) and 0 <= value <= maximum


@dataclass(frozen=True)
class Row:
    label: str
    remaining: float
    reset: float | None = None
    observed: float = field(default_factory=time.time)

    def percent(self, now=None):
        now = time.time() if now is None else now
        if (not _number(self.remaining, 100) or not -300 <= now - self.observed <= 86400
                or (self.reset is not None and self.reset <= now)):
            return "—"
        return "<1%" if 0 < self.remaining < 1 else f"{int(self.remaining + 0.5)}%"


@dataclass(frozen=True)
class Result:
    rows: tuple[Row, ...] = ()
    error: str = ""
    path: str = ""


def _version(path):
    return tuple(int(v) for v in re.findall(r"[0-9]{1,6}", path.name)[:3])


def _locations(name):
    home = Path.home()
    # A desktop launcher typically inherits a shorter PATH than a terminal.
    for directory in os.get_exec_path():
        if os.path.isabs(directory):
            yield Path(directory) / name
    for directory in (".local/bin", "bin", f".{name}/bin", f".local/share/{name}/bin",
                      f".{name}", ".local/share/flowisland/tools", ".npm-global/bin",
                      ".volta/bin", ".local/share/pnpm", ".bun/bin", ".asdf/shims"):
        yield home / directory / name
    for directory in ("/usr/local/bin", "/usr/bin", "/snap/bin"):
        yield Path(directory) / name
    if name == "codex":
        for base, subdir in ((home / ".nvm/versions/node", "bin"),
                             (home / ".local/share/fnm/node-versions", "installation/bin"),
                             (home / ".local/share/mise/installs/node", "bin")):
            try:
                for item in sorted(base.glob("*"), key=_version, reverse=True):
                    if not _version(item):
                        continue
                    yield item / subdir / name
            except OSError:
                continue
    app = "Codex" if name == "codex" else "Antigravity"
    for base in (Path("/opt"), Path("/usr/share"), Path("/usr/lib"), home / ".local/share",
                 home / ".local/opt"):
        for directory in (base / app, base / app.lower()):
            for subdir in ("resources", "resources/bin", "resources/app/bin", "bin"):
                yield directory / subdir / name


def discover(provider: str, manual: str = "") -> str:
    """Prefer an explicit absolute path; an invalid selection must never fall back."""
    if provider not in _TIMEOUT:
        return ""
    try:
        candidates = (Path(manual).expanduser(),) if manual else _locations(provider)
        for path in candidates:
            if not path.is_absolute() or path.name not in (provider, provider + ".js"):
                continue
            try:
                if not path.is_file() or not os.access(path, os.X_OK):
                    continue
                actual = path.resolve(strict=True)
                # A desktop launcher called "codex" may be on PATH as a symlink.
                if (actual.parent / "resources/app.asar").is_file():
                    embedded = actual.parent / "resources" / provider
                    if embedded.is_file() and os.access(embedded, os.X_OK):
                        return str(embedded)
                    continue
                if actual.name.lower() in ("antigravity", "electron", "electron.exe"):
                    continue
                return str(path)
            except (OSError, RuntimeError, ValueError):
                continue
    except (TypeError, OSError, RuntimeError, ValueError):
        pass
    return ""


def _dict(value):
    return value if isinstance(value, dict) else {}


def _items(data, name):
    items = _dict(data).get(name)
    if isinstance(items, list):
        yield from (item for item in items if isinstance(item, dict))


def _codex_rows(data, now):
    limits = _dict(data.get("rateLimitsByLimitId")).get("codex")
    if not isinstance(limits, dict):
        limits = _dict(data.get("rateLimits"))
    if limits.get("limitId") not in (None, "codex"):
        return ()
    rows = []
    for key, label in (("primary", "主额度"), ("secondary", "次额度")):
        window = _dict(limits.get(key))
        used, reset = window.get("usedPercent"), window.get("resetsAt")
        if not _number(used, 100):
            continue
        if reset is not None and (not _number(reset, _MAX_TIMESTAMP) or reset <= now):
            continue
        minutes = window.get("windowDurationMins")
        if _number(minutes, 525600) and minutes:
            label = ("每周" if minutes == 10080 else f"{minutes / 60:g} 小时"
                     if minutes % 60 == 0 else f"{minutes:g} 分钟")
        rows.insert(0 if minutes == 300 else len(rows), Row("Codex " + label, 100 - used, reset, now))
    return tuple(rows)


def _reset_time(text):
    # Python 3.10 needs an explicit offset for Z and 3 or 6 fractional digits.
    text = re.sub(r"\.(\d+)", lambda m: "." + m[1][:6].ljust(6, "0"), text)
    when = datetime.fromisoformat(text.replace("Z", "+00:00"))
    if when.tzinfo is None:
        when = when.replace(tzinfo=timezone.utc)
    return when.timestamp()


def _agy_rows(data, now):
    if data.get("status") != "SUCCESS":
        return ()
    rows = []
    for group in _items(_dict(data.get("command")).get("data"), "groups"):
        name = group.get("name")
        if not isinstance(name, str) or not name.strip() or len(name) > 80 or not name.isprintable():
            continue
        name = {"Gemini Models": "Gemini", "Claude and GPT models": "Claude / GPT"}.get(name, name)
        buckets = []
        for item in _items(group, "buckets"):
            window = item.get("window")
            if not isinstance(window, str) or not window.strip() or len(window) > 40 or not window.isprintable():
                continue
            amount, reset = item.get("remaining_fraction"), item.get("reset_time")
            try:
                if isinstance(amount, str):
                    amount = float(amount)
                if not _number(amount, 1):
                    continue
                if reset is not None:
                    reset = _reset_time(reset)
                    if not now < reset <= _MAX_TIMESTAMP:
                        continue
            except (TypeError, ValueError, OverflowError, OSError):
                continue
            period = {"5h": "5 小时", "weekly": "每周"}.get(window, window)
            row = Row(name + " " + period, amount * 100, reset, now)
            buckets.insert(0 if window == "5h" else len(buckets), row)
        if name == "Gemini":
            rows[:0] = buckets
        else:
            rows.extend(buckets)
    return tuple(rows)


def _hint(message):
    # Error text may contain account details, file names and login URLs. Never return it.
    text = message[:8192].lower().replace("_", " ")

    def status(code):
        return re.search(r'(?:^|\b(?:http(?:/\d(?:\.\d)?| error)?|status(?: code)?|code)["\']?\s*(?:[:=]\s*)?["\']?)'
                         + str(code) + r"\b", text)

    def has(*patterns):
        return any(p in text for p in patterns)

    if status(401) or has("invalid grant", "unauthorized", "unauthenticated", "token expired"):
        return "登录验证失败，请重新登录后刷新"
    if status(403) or has("forbidden", "permission denied", "access denied", "权限不足"):
        return _DENIED
    if status(408) or status(504) or has("timeout", "deadline exceeded", "timed out", "超时"):
        return _TIMEOUT_HINT
    if status(502) or status(503) or has("network", "failed to connect", "error sending request",
                                       "connection refused", "econn", "tls handshake", "无法连接"):
        return "无法连接额度服务，请检查网络或代理"
    if status(-32601) or has("method not found", "unknown command", "unknown flag", "unsupported",
                             "unexpected argument", "not supported", "不支持"):
        return "当前查询方式不受支持，请检查客户端版本"
    if has("not logged in", "not signed in", "not authenticated", "authentication required",
           "session expired", "login required", "please log in", "please sign in", "codex login",
           "agy login", "需要登录", "未登录", "重新登录"):
        return "请先登录对应客户端，再刷新额度"
    return _FAILED


class _QueryError(Exception):
    pass


def _pump(pipe, events, channel, limit):
    # Both pipes must be drained concurrently, including on Windows test hosts.
    try:
        for _ in range(2048):
            line = pipe.readline(limit + 1)
            if not line:
                return
            limit -= len(line)
            if limit < 0:
                break
            events.put((channel, line))
        events.put(("limit", b""))
    except (OSError, ValueError):
        pass
    finally:
        events.put((channel, None))


def _exchange(process, provider, cancel, deadline):
    events = SimpleQueue()
    for channel, limit in (("stdout", 2 * 1024 * 1024), ("stderr", 64 * 1024)):
        Thread(target=_pump, args=(getattr(process, channel), events, channel, limit), daemon=True).start()
    stage = 1
    output, errors = bytearray(), bytearray()
    closed = 0
    if provider == "codex":
        if cancel.is_set():
            raise _QueryError(_CANCELLED)
        process.stdin.write(b'{"id":1,"method":"initialize","params":{"clientInfo":{"name":"flow_island","version":"1.0"}}}\n')
        process.stdin.flush()
    while True:
        if cancel.is_set():
            raise _QueryError(_CANCELLED)
        if time.monotonic() >= deadline:
            raise _QueryError(_TIMEOUT_HINT)
        if closed == 2:
            if process.poll() is not None:
                break
            cancel.wait(0.02)
            continue
        try:
            channel, line = events.get(timeout=0.05)
        except Empty:
            continue
        if channel == "limit":
            raise _QueryError("额度响应过大，已停止查询")
        if line is None:
            closed += 1
        elif channel == "stderr":
            errors.extend(line)
        elif provider == "agy":
            output.extend(line)
        else:
            try:
                message = _dict(json.loads(line))
            except ValueError:
                continue
            rpc_id = message.get("id")
            if type(rpc_id) not in (int, float) or rpc_id != stage:
                continue
            if message.get("error") is not None or not isinstance(message.get("result"), dict):
                raise _QueryError(_hint(line.decode("utf-8", "replace")))
            if stage == 2:
                return _codex_rows(message["result"], time.time())
            if cancel.is_set():
                raise _QueryError(_CANCELLED)
            stage = 2
            process.stdin.write(b'{"method":"initialized","params":{}}\n'
                                b'{"id":2,"method":"account/rateLimits/read","params":{}}\n')
            process.stdin.flush()

    if provider == "agy" and process.returncode == 0:
        try:
            data = _dict(json.loads(output))
            if data.get("status") == "SUCCESS":
                return _agy_rows(data, time.time())
        except ValueError:
            pass
    raise _QueryError(_hint((errors + output).decode("utf-8", "replace")))


def _stop(process, aborted):
    # A wrapper can exit while its child still holds our pipes. Terminate only
    # the new session created for this probe, before reaping its leader.
    if aborted and os.name == "posix" and process.returncode is None:
        try:
            os.killpg(process.pid, signal.SIGTERM)
        except ProcessLookupError:
            pass
    if process.stdin:
        try:
            process.stdin.close()
        except OSError:
            pass
    try:
        process.wait(timeout=0.25)
    except subprocess.TimeoutExpired:
        try:
            if os.name == "posix":
                os.killpg(process.pid, signal.SIGKILL)
            else:
                process.kill()
        except ProcessLookupError:
            pass
        process.wait()


def read(provider: str, manual: str = "", cancel: Event | None = None) -> Result:
    """Blocking call intended for a worker. Only validated rows and fixed hints escape."""
    cancel = cancel or Event()
    if cancel.is_set():
        return Result(error=_CANCELLED)
    path = discover(provider, manual)
    if not path:
        name = "Codex CLI" if provider == "codex" else "Antigravity CLI"
        return Result(error="指定的程序不可用，请检查路径和执行权限" if manual else f"未找到 {name}，请安装或指定路径")
    args = ["app-server"] if provider == "codex" else ["usage", "--json"]
    folder = str(Path(path).parent)
    # npm wrappers launched by a desktop session may need their sibling Node.
    env = os.environ.copy()
    if (Path(folder) / "node").is_file():
        env["PATH"] = folder + os.pathsep + env.get("PATH", os.defpath)
    if cancel.is_set():
        return Result(error=_CANCELLED, path=path)
    try:
        with subprocess.Popen([path, *args], cwd=folder, env=env, start_new_session=os.name == "posix",
                              stdin=subprocess.PIPE if provider == "codex" else subprocess.DEVNULL,
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE) as process:
            aborted = True
            try:
                rows = _exchange(process, provider, cancel, time.monotonic() + _TIMEOUT[provider])
                aborted = False
            finally:
                _stop(process, aborted)
        if cancel.is_set():
            return Result(error=_CANCELLED, path=path)
        return Result(rows, "" if rows else _NO_DATA, path)
    except _QueryError as error:
        return Result(error=str(error), path=path)
    except PermissionError:
        return Result(error=_DENIED, path=path)
    except (OSError, ValueError, OverflowError, RecursionError, subprocess.SubprocessError):
        return Result(error=_FAILED, path=path)

"""Offline tests. Every launched command is a temporary local Python fixture."""

import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from flowisland import quota


NOW = 1893456000
CODEX = {"rateLimitsByLimitId": {"codex": {
    "limitId": "codex", "primary": {"windowDurationMins": 10080, "usedPercent": 83.5},
    "secondary": {"windowDurationMins": 300, "usedPercent": 0, "resetsAt": NOW + 3600},
}}}
AGY = {"status": "SUCCESS", "command": {"data": {"groups": [
    None,
    {"name": "Claude and GPT models", "buckets": [{"window": "weekly", "remaining_fraction": 0.5}]},
    {"name": "Gemini Models", "buckets": [
        False, {}, {"window": "weekly", "remaining_fraction": 0.95, "reset_time": "2030-01-01T09:00:00+08:00"},
        {"window": "5h", "remaining_fraction": "0.83", "reset_time": "2030-01-01T01:00:00.123456789Z"},
    ]},
]}}}


class QuotaTests(unittest.TestCase):
    def test_codex_percentages_and_sort_order(self):
        rows = quota._codex_rows(CODEX, NOW)
        self.assertEqual([row.label for row in rows], ["Codex 5 小时", "Codex 每周"])
        self.assertEqual([row.percent(NOW) for row in rows], ["100%", "17%"])
        self.assertEqual(rows[0].percent(NOW + 3600), "—")
        self.assertEqual(rows[1].percent(NOW + 86401), "—")
        self.assertEqual(quota.Row("a", 0.9).percent(), "<1%")

    def test_codex_rejects_wrong_buckets(self):
        primary = {"usedPercent": 75, "windowDurationMins": 10080}
        limits = {"primary": primary}
        self.assertEqual(quota._codex_rows({"rateLimits": limits}, NOW)[0].percent(NOW), "25%")
        self.assertFalse(quota._codex_rows({"rateLimits": {**limits, "limitId": "other"}}, NOW))
        for value in (False, "0", -0.01, 100.01, None, float("nan"), float("inf")):
            self.assertFalse(quota._codex_rows({"rateLimits": {"primary": {"usedPercent": value}}}, NOW))
        for reset in (True, "123", -1, NOW, NOW - 1, 10**50):
            primary["resetsAt"] = reset
            self.assertFalse(quota._codex_rows({"rateLimits": limits}, NOW))

    def test_agy_string_fractions_and_utc(self):
        rows = quota._agy_rows(AGY, NOW)
        self.assertEqual([r.label for r in rows], ["Gemini 5 小时", "Gemini 每周", "Claude / GPT 每周"])
        self.assertEqual([r.percent(NOW) for r in rows], ["83%", "95%", "50%"])
        self.assertAlmostEqual(rows[0].reset, NOW + 3600.123456, places=5)
        self.assertEqual(rows[1].reset, NOW + 3600)
        self.assertEqual(len(quota._agy_rows(AGY, NOW + 4000)), 1)

    def test_agy_invalid_values(self):
        sample = {"status": "SUCCESS", "command": {"data": {"groups": [
            {"name": "Gemini", "buckets": [{"window": "5h", "remaining_fraction": value}
                                          for value in (False, 1.3, -1, "NaN", "abc", [], {})]},
            {"name": 7, "buckets": []}, {"name": "Other", "buckets": None}
        ]}}}
        self.assertFalse(quota._agy_rows(sample, NOW))
        self.assertFalse(quota._agy_rows({**AGY, "status": "ERROR"}, NOW))

    def test_error_hints(self):
        for text, hint in (("HTTP/2 401", "登录"), ("PERMISSION_DENIED", "拒绝"),
                           ("dns network error", "网络"), ("unexpected argument", "支持"),
                           ("status 504", "超时"), ('{"code":-32601}', "支持")):
            self.assertIn(hint, quota._hint(text))
        self.assertEqual(quota._hint("request id 401"), quota._FAILED)


class DiscoveryTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.home = Path(folder.name).resolve()
        home = patch.object(Path, "home", return_value=self.home)
        home.start()
        self.addCleanup(home.stop)

    def executable(self, name):
        tool = self.home / name
        tool.parent.mkdir(parents=True, exist_ok=True)
        tool.write_bytes(b"#!/bin/sh\nexit 1\n")
        tool.chmod(0o755)
        return tool

    def test_manual_choice_is_strict(self):
        cli = self.executable("cli folder/codex")
        with patch.dict(os.environ, PATH=os.pathsep.join([".", str(cli.parent)])):
            self.assertEqual(quota.discover("codex"), str(cli))
            self.assertEqual(quota.discover("codex", str(cli)), str(cli))
            self.assertFalse(quota.discover("codex", "codex"))
            self.assertFalse(quota.discover("codex", str(self.home / "missing/codex")))
            self.assertFalse(quota.discover("agy", str(self.executable("Antigravity"))))

    def test_desktop_prefers_cli(self):
        gui = self.executable("desktop/codex")
        self.executable("desktop/resources/app.asar")
        self.assertFalse(quota.discover("codex", str(gui)))
        binary = self.executable("desktop/resources/codex")
        self.assertEqual(quota.discover("codex", str(gui)), str(binary))

    def test_node_versions_and_local_bin(self):
        old = self.executable(".nvm/versions/node/v9.2.1/bin/codex")
        new = self.executable(".nvm/versions/node/v22.0.3/bin/codex")
        locations = list(quota._locations("codex"))
        self.assertLess(locations.index(new), locations.index(old))
        binary = self.executable(".local/bin/agy")
        with patch.dict(os.environ, PATH=""):
            self.assertEqual(quota.discover("agy"), str(binary))


class CommandTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory(prefix="FlowIsland quota ")
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.script = self.root / "protocol.py"

    def query(self, provider, code, cancel=None, timeout=4):
        self.script.write_text("import sys, json, time\n" + code, encoding="utf-8")
        real_popen = subprocess.Popen
        path = str(self.root / provider)
        children = []

        def start(args, **kwargs):
            self.assertEqual(args[0], path)
            self.assertFalse(kwargs.get("shell"))
            process = real_popen([sys.executable, "-u", str(self.script), *args[1:]], **kwargs)
            children.append(process)
            return process

        with patch.object(quota, "discover", return_value=path), \
                patch.object(subprocess, "Popen", side_effect=start), \
                patch.dict(quota._TIMEOUT, {provider: timeout}):
            result = quota.read(provider, cancel=cancel)
        self.assertTrue(all(child.poll() is not None for child in children))
        self.assertEqual(result.path, path)
        return result

    def test_codex_protocol(self):
        result = self.query("codex", """
assert sys.argv[1:] == ["app-server"]
first = json.loads(input())
assert first["method"] == "initialize" and first["id"] == 1
print("unrelated line")
print('{"method":"update"}')
print('{"id":true,"error":{"message":"invalid"}}')
print('{"id":1,"result":{}}')
assert json.loads(input())["method"] == "initialized"
request = json.loads(input())
assert request["method"] == "account/rateLimits/read" and request["id"] == 2
print('{"id":"2","error":{}}')
print('{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":84,"windowDurationMins":10080}}}}')
assert not sys.stdin.read()
""")
        self.assertFalse(result.error)
        self.assertEqual(result.rows[0].percent(), "16%")

    def test_agy_protocol(self):
        result = self.query("agy", """
assert sys.argv[1:] == ["usage", "--json"]
assert not sys.stdin.read()
print(json.dumps(%r, indent=2))
""" % AGY)
        self.assertFalse(result.error)
        self.assertTrue(any(r.label.startswith("Claude") for r in result.rows))

    def test_private_errors_never_returned(self):
        for provider, code in (("agy", 'sys.exit("not logged in PRIVATE")'),
                               ("codex", 'input(); print(\'{"id":1,"error":{"code":401,"message":"PRIVATE"}}\')')):
            result = self.query(provider, code)
            self.assertIn("登录", result.error)
            self.assertNotIn("PRIVATE", result.error)
            self.assertFalse(result.rows)
        self.assertTrue(self.query("agy", "print('broken JSON')").error)
        self.assertTrue(self.query("agy", "print('x' * 2200000)").error)

    def test_cancel_before_codex_query(self):
        stop = threading.Event()
        stop.set()
        with patch.object(quota, "discover") as discovery:
            self.assertIn("取消", quota.read("codex", cancel=stop).error)
            discovery.assert_not_called()

    def test_timeout_and_cancellation(self):
        for provider in ("codex", "agy"):
            result = self.query(provider, "time.sleep(30)", timeout=0.1)
            self.assertIn("超时", result.error)
            stop = threading.Event()
            timer = threading.Timer(0.3, stop.set)
            timer.start()
            try:
                result = self.query(provider, "time.sleep(30)", cancel=stop)
                self.assertIn("取消", result.error)
            finally:
                timer.cancel()


if __name__ == "__main__":
    unittest.main()

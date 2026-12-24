"""Use synthetic X11 output and disposable user profiles only."""

import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import call, patch

from flowisland import desktop


@patch.dict(os.environ, {"DISPLAY": ":99"})
class FullscreenTests(unittest.TestCase):
    @patch.object(desktop, "_xprop")
    def test_only_active_window_state_is_queried(self, xprop):
        xprop.side_effect = [
            "_NET_ACTIVE_WINDOW(WINDOW): window id # 0x40000a",
            "_NET_WM_STATE(ATOM) = _NET_WM_STATE_ABOVE, _NET_WM_STATE_FULLSCREEN",
        ]
        self.assertTrue(desktop.is_fullscreen())
        self.assertEqual(xprop.call_args_list, [
            call("-root", "_NET_ACTIVE_WINDOW"), call("-id", "0x40000a", "_NET_WM_STATE"),
        ])

    @patch.object(desktop, "_xprop")
    def test_empty_or_invalid_window(self, xprop):
        for value in ("0x0", "0x123 extra", "unknown"):
            xprop.return_value = "_NET_ACTIVE_WINDOW(WINDOW): window id # " + value
            self.assertFalse(desktop.is_fullscreen())
        self.assertEqual(xprop.call_count, 3)
        with patch.dict(os.environ, {"DISPLAY": ""}):
            self.assertFalse(desktop.is_fullscreen())
        self.assertEqual(xprop.call_count, 3)

    @patch.object(desktop, "_xprop")
    def test_maximized_hidden_and_missing_atom(self, xprop):
        for state in ("MAXIMIZED_HORZ, _NET_WM_STATE_MAXIMIZED_VERT", "FULLSCREEN_SUFFIX",
                      "FULLSCREEN, _NET_WM_STATE_HIDDEN", ""):
            xprop.side_effect = ["_NET_ACTIVE_WINDOW(WINDOW) = 0x123",
                                 "_NET_WM_STATE(ATOM) = _NET_WM_STATE_" + state]
            self.assertFalse(desktop.is_fullscreen())

    @patch.object(desktop.subprocess, "run")
    def test_no_xprop_timeout_or_vanished_window(self, run):
        run.side_effect = [FileNotFoundError(), subprocess.TimeoutExpired("xprop", 0.5),
                           subprocess.CompletedProcess(["xprop"], 1, stdout="")]
        for _ in range(3):
            self.assertFalse(desktop.is_fullscreen())
        self.assertLessEqual(run.call_args.kwargs["timeout"], 1)
        self.assertFalse(run.call_args.kwargs.get("shell", False))


class AutostartTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name).resolve()
        self.config = self.root / "test config"
        self.entry = self.config / "autostart" / "flowisland.desktop"
        environ = patch.dict(os.environ, {"XDG_CONFIG_HOME": str(self.config)})
        environ.start()
        self.addCleanup(environ.stop)
        self.portable = self.root / "测试 浮岛 50% $"
        module = patch.object(desktop, "__file__", str(self.portable / "lib/flowisland/desktop.py"))
        module.start()
        self.addCleanup(module.stop)
        self.launcher = self.portable / "flowisland"
        self.launcher.parent.mkdir()
        self.launcher.write_text("#!/bin/sh\nexit 0\n", encoding="utf-8")
        self.launcher.chmod(0o755)

    def test_portable_opt_in_idempotence_and_disable(self):
        self.assertFalse(desktop.autostart_enabled())
        desktop.set_autostart(False)
        self.assertFalse(self.config.exists())
        desktop.set_autostart(True)
        self.assertTrue(desktop.autostart_enabled())
        first = self.entry.read_bytes()
        self.assertIn("50%% \\\\$", first.decode())
        self.assertIn("Exec=" + desktop._quoted_exec(self.launcher), first.decode().splitlines())
        self.assertEqual(list(self.entry.parent.iterdir()), [self.entry])
        desktop.set_autostart(True)
        self.assertEqual(self.entry.read_bytes(), first)
        desktop.set_autostart(False)
        self.assertFalse(desktop.autostart_enabled())
        self.assertFalse(self.entry.exists())

    def test_packaged_launcher_and_switch_from_portable(self):
        desktop.set_autostart(True)
        usr = self.root / "usr"
        launcher = usr / "bin/flowisland"
        launcher.parent.mkdir(parents=True)
        launcher.write_bytes(self.launcher.read_bytes())
        launcher.chmod(0o755)
        with patch.object(desktop, "__file__", str(usr / "lib/flowisland/flowisland/desktop.py")):
            self.assertEqual(desktop._launcher(), launcher)
            self.assertFalse(desktop.autostart_enabled())
            desktop.set_autostart(True)
            self.assertTrue(desktop.autostart_enabled())
            self.assertIn("Exec=" + desktop._quoted_exec(launcher),
                          self.entry.read_text(encoding="utf-8").splitlines())

    def test_unknown_desktop_entry_never_modified(self):
        self.entry.parent.mkdir(parents=True)
        other = b"[Desktop Entry]\nName=FlowIsland\nExec=other\n"
        self.entry.write_bytes(other)
        self.assertFalse(desktop.autostart_enabled())
        for enabled in (True, False):
            with self.assertRaises(OSError):
                desktop.set_autostart(enabled)
            self.assertEqual(self.entry.read_bytes(), other)

    def test_link_is_not_followed(self):
        self.entry.parent.mkdir(parents=True)
        with patch.object(Path, "lstat", return_value=os.stat_result((0o120777,) + (0,) * 9)):
            for enabled in (True, False):
                with self.assertRaises(OSError):
                    desktop.set_autostart(enabled)
        self.assertFalse(self.entry.exists())

    def test_quoted_exec_and_invalid_paths(self):
        original = '/tmp/有 空格/"dollar $/' + chr(96) + "test" + chr(96) + r"\100%/app"
        escaped = desktop._quoted_exec(original)
        self.assertIn(r"\\\\100%%", escaped)
        self.assertIn(r"\\$", escaped)
        self.assertIn(r'\\"', escaped)
        self.assertEqual(escaped.count("\\\\" + chr(96)), 2)
        for value in ("/bad\nExec=evil", "/abc/def=1/bin", "/tmp/a\rb"):
            with self.assertRaises(OSError):
                desktop._quoted_exec(value)

    def test_missing_launcher_and_relative_xdg(self):
        self.launcher.unlink()
        with self.assertRaises(OSError):
            desktop.set_autostart(True)
        self.assertFalse(self.entry.exists())
        with patch.dict(os.environ, {"XDG_CONFIG_HOME": "relative"}), \
                patch.object(Path, "home", return_value=self.root):
            self.assertEqual(desktop._entry_path(), self.root / ".config/autostart/flowisland.desktop")

    def test_conflicting_entry_created_during_enable(self):
        def race(source, target):
            Path(target).write_bytes(b"new external file")
            raise FileExistsError()

        with patch.object(os, "link", side_effect=race):
            with self.assertRaises(OSError):
                desktop.set_autostart(True)
        self.assertEqual(self.entry.read_bytes(), b"new external file")
        self.assertEqual(list(self.entry.parent.iterdir()), [self.entry])


if __name__ == "__main__":
    unittest.main()

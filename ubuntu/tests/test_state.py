"""User settings and local activity tests, independent of Qt or real accounts."""
import os
from pathlib import Path
import tempfile
import time
import unittest
from unittest.mock import patch

from flowisland import state


class SettingsTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.path = Path(directory.name)

    def test_choices_restore_and_cycle(self):
        item = state.Settings(self.path)
        self.assertEqual(item.enabled(), ["codex", "agy"])
        item.update(codex=False, agy=False)
        item.cycle(-1)
        self.assertEqual(item["mode"], "clock")
        item.cycle(2)
        item.save()
        after = state.Settings(self.path)
        self.assertEqual(after.enabled(), [])
        self.assertEqual(after["mode"], "cpu")

    def test_pets_are_opt_in_and_independent_of_window_motion(self):
        settings = state.Settings(self.path)
        self.assertFalse(settings["pets"])
        settings.update(pets=True, motion=False)
        settings.save()
        restored = state.Settings(self.path)
        self.assertTrue(restored["pets"])
        self.assertEqual(restored["pet_id"], "spider-duo")
        self.assertFalse(restored["motion"])
        state.write_json(settings.file, {"pets": "false", "pet_id": "../../bad"})
        restored = state.Settings(self.path)
        self.assertFalse(restored["pets"])
        self.assertEqual(restored["pet_id"], "spider-duo")

    def test_pet_settings_compatibility_and_strict_levels(self):
        state.write_json(self.path / "settings.json", {"pets": True, "theme": "dark"})
        restored = state.Settings(self.path)
        self.assertTrue(restored["pets"])
        self.assertFalse(restored["pet_solo"])
        self.assertTrue(restored["pet_fullscreen"])
        self.assertFalse(restored["pet_eco"])
        self.assertEqual(restored["theme"], "dark")
        for key in state.PET_LEVEL_NAMES:
            self.assertEqual(restored[key], 100)
            for level in (*state.PET_LEVELS, -3, 61, 90, 141, True, "120", 60.0, None):
                with self.subTest(key=key, level=level):
                    state.write_json(restored.file, {key: level})
                    expected = level if type(level) is int and level in state.PET_LEVELS else 100
                    self.assertEqual(state.Settings(self.path)[key], expected)

    def test_old_single_mode_and_malformed_multiple_modes(self):
        for mode in state.MODES:
            with self.subTest(mode=mode):
                state.write_json(self.path / "settings.json", {"mode": mode, "codex": False, "agy": False})
                item = state.Settings(self.path)
                self.assertEqual(item.selected(), (mode,))
                item.save()
                self.assertEqual(state.Settings(self.path).selected(), (mode,))
        for modes in (None, [], ["bad", 3, {}], "cpu", {"gpu": True}):
            state.write_json(self.path / "settings.json",
                             {"mode": "clock", "modes": modes, "codex": False, "agy": False})
            self.assertEqual(state.Settings(self.path).selected(), ("clock",))
        state.write_json(self.path / "settings.json",
                         {"modes": ["ram", "bad", "cpu", "ram"], "codex": False, "agy": False})
        self.assertEqual(state.Settings(self.path).selected(), ("cpu", "ram"))

    def test_combination_persists_but_detail_does_not(self):
        settings = state.Settings(self.path)
        self.assertEqual(settings.selected(), ("codex", "agy"))
        settings.update(codex=False, agy=False)
        self.assertFalse(settings.toggle_mode("music"))
        self.assertTrue(settings.toggle_mode("clock"))
        self.assertTrue(settings.toggle_mode("ram"))
        self.assertEqual(settings.selected(), ("music", "ram", "clock"))
        self.assertFalse(settings.cycle(-1))
        self.assertEqual(settings.visible_modes(), ("clock",))
        settings.save()
        self.assertNotIn("compact_page", state.read_json(settings.file))
        loaded = state.Settings(self.path)
        self.assertEqual(loaded.visible_modes(), ("music", "ram", "clock"))
        loaded["agy"] = True
        self.assertEqual(loaded.visible_modes(), ("agy",))
        self.assertFalse(loaded.cycle(1))
        self.assertTrue(loaded.toggle_mode("gpu"))
        self.assertEqual(loaded.selected(), ("agy", "gpu"))
        loaded["agy"] = False
        self.assertEqual(loaded.selected(), ("music", "ram", "clock"))

    def test_quota_choices_do_not_affect_detection_or_plain_profile(self):
        settings = state.Settings(self.path)
        self.assertTrue(settings.toggle_mode("codex"))
        self.assertFalse(settings.toggle_mode("agy"))
        self.assertTrue(settings.toggle_mode("clock"))
        self.assertEqual(settings.enabled(), ["codex", "agy"])
        self.assertEqual(settings.visible_modes(), ("agy", "clock"))
        settings["agy"] = False
        self.assertEqual(settings.selected(), ("clock",))
        self.assertFalse(settings.toggle_mode("agy"))
        self.assertTrue(settings.toggle_mode("cpu"))
        settings["agy"] = True
        self.assertEqual(settings.selected(), ("agy", "cpu", "clock"))
        settings.update(codex=False, agy=False)
        self.assertEqual(settings.selected(), ("music",))
        settings.toggle_mode("ram")
        settings.save()
        restored = state.Settings(self.path)
        self.assertEqual(restored.selected(), ("music", "ram"))
        restored.update(codex=True, agy=True)
        self.assertEqual(restored.selected(), ("agy", "cpu", "clock"))

    def test_unsupported_or_disabled_quota_falls_back(self):
        for modes in ([], "cpu", ["bad", {}], ["agy"]):
            state.write_json(self.path / "settings.json", dict(
                quota_modes=modes, agy=False, agy_label=3, codex_label="bad\nlabel"))
            settings = state.Settings(self.path)
            self.assertEqual(settings.selected(), ("codex",))
            self.assertEqual(settings["codex_label"], "")
            self.assertEqual(settings["agy_label"], "")

    def test_invalid_profile(self):
        state.write_json(self.path / "settings.json",
                         {"x": 8.2, "position": "unknown", "mode": "unknown",
                          "codex": "false", "agy": False, "token": "discard"})
        saved = state.Settings(self.path)
        self.assertEqual(saved["mode"], "music")
        self.assertEqual(saved["position"], "center")
        self.assertEqual(saved["x"], .5)
        self.assertEqual(saved.enabled(), ["codex"])
        self.assertNotIn("token", saved)
        (self.path / "settings.json").write_text("{", encoding="utf-8")
        self.assertEqual(state.Settings(self.path), state.DEFAULTS)

    def test_small_monitor_and_float(self):
        prefs = state.Settings(self.path)
        area = (-1366, 45, 1366, 723)
        prefs.update(position="float", x=1., y=1.)
        self.assertEqual(state.position(area, (404, 392), prefs), (-404, 376))
        self.assertEqual(state.position(area, (166, 38), prefs), (-166, 730))
        prefs.update(x=0., y=0.)
        self.assertEqual(state.position(area, (404, 392), prefs), (-1366, 45))
        prefs["position"] = "center"
        self.assertEqual(state.position(area, (166, 38), prefs), (-766, 52))

    def test_task_age_and_completion(self):
        with patch.object(state, "CACHE", self.path):
            state.progress(36, "进度")
            self.assertEqual(state.job()["value"], 36)
            with self.assertRaises(ValueError):
                state.progress(101, "无效")
            state.progress(100, "完成")
            with patch.object(state.time, "time", return_value=time.time()+10):
                self.assertEqual(state.job(), {})

    def test_only_recent_partial_downloads(self):
        for name in ("active.part", "old.crdownload", "finished.zip"):
            (self.path / name).write_bytes(b"warm")
        os.utime(self.path / "old.crdownload", (1000, 1000))
        self.assertEqual([x[1:] for x in state.downloads(self.path)], [("active", 4)])


if __name__ == "__main__":
    unittest.main()

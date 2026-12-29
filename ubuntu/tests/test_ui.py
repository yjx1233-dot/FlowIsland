"""Qt interaction checks using only an offscreen window and disposable settings."""

from importlib.util import find_spec
from itertools import combinations
import os
import tempfile
from threading import Event
import unittest
from unittest.mock import patch

from flowisland import desktop, quota, state, system


HAS_QT = find_spec("PyQt6") is not None
if HAS_QT:
    from PyQt6.QtCore import QPoint, QPointF, Qt
    from PyQt6.QtGui import QWheelEvent
    from PyQt6.QtTest import QTest
    from PyQt6.QtWidgets import QApplication, QMenu

    from flowisland.ui import Island
    from flowisland.view import compact_layout


@unittest.skipUnless(HAS_QT, "PyQt6 is not installed")
class IslandTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        env = patch.dict(os.environ, {"QT_QPA_PLATFORM": "offscreen"})
        env.start()
        cls.addClassCleanup(env.stop)
        cls.app = QApplication.instance() or QApplication(["flowisland-ui-test", "-platform", "offscreen"])
        if cls.app.platformName() != "offscreen":
            raise unittest.SkipTest("An existing desktop QApplication is in use")
        cls.addClassCleanup(cls.app.setQuitOnLastWindowClosed, cls.app.quitOnLastWindowClosed())
        cls.app.setQuitOnLastWindowClosed(False)

    def setUp(self):
        profile = tempfile.TemporaryDirectory()
        self.addCleanup(profile.cleanup)
        self.directory = profile.name
        self.config = state.Settings(self.directory)
        self.config["motion"] = False

        self.services = []
        for module, name, value in (
            (quota, "read", quota.Result()), (system.Sampler, "sample", {}),
            (system, "media", {}), (system, "media_control", False),
            (desktop, "is_fullscreen", False), (desktop, "set_autostart", None),
            (state, "downloads", []), (state, "job", {}),
        ):
            mock = patch.object(module, name, return_value=value)
            self.services.append(mock.start())
            self.addCleanup(mock.stop)
        discovery = patch.object(quota, "discover", return_value="")
        discovery.start()
        self.addCleanup(discovery.stop)

        self.island = Island(self.config, offline=True)
        self.addCleanup(self.close_island)
        self.codex = quota.Result(rows=(quota.Row("Codex 每周", 16),))
        self.agy = quota.Result(rows=(quota.Row("Gemini 5 小时", 83), quota.Row("Gemini 每周", 95)))
        self.island.results.update(codex=self.codex, agy=self.agy)
        self.island.reveal()
        self.draw("mini")

    def close_island(self):
        self.island.shutdown()
        self.island.close()
        self.island.deleteLater()
        self.app.processEvents()

    def tearDown(self):
        for service in self.services:
            service.assert_not_called()

    def draw(self, page):
        self.app.processEvents()
        self.assertTrue(self.island.isVisible())
        self.assertEqual(self.island.page, page)
        image = self.island.grab().toImage()
        self.assertFalse(image.isNull())
        self.assertGreater(image.pixelColor(image.width() // 2, image.height() // 2).alpha(), 0)
        self.assertTrue(self.island.targets, page)

    def click(self, action, page):
        self.assertIn(action, self.island.targets)
        center = self.island.targets[action].center()
        self.assertEqual(self.island.hit(center), action)
        QTest.mouseClick(self.island, Qt.MouseButton.LeftButton,
                         Qt.KeyboardModifier.NoModifier, center.toPoint())
        self.draw(page)

    def roll(self, delta):
        self.island.last_wheel = 0.
        event = QWheelEvent(QPointF(32, 17), QPointF(32, 17), QPoint(), QPoint(0, delta),
                            Qt.MouseButton.NoButton, Qt.KeyboardModifier.NoModifier,
                            Qt.ScrollPhase.ScrollUpdate, False)
        self.app.sendEvent(self.island, event)

    def fill_metrics(self):
        self.island.sensor_data = dict(
            cpu_name="Test CPU", cpu_percent=41, cpu_temp=57,
            ram_used=3 * 2**30, ram_total=8 * 2**30,
            volume=28, muted=False, plugged=True, battery=79,
            gpus=[dict(name="GPU test", temp=54, percent=36, used=2**30, total=4 * 2**30)],
        )
        self.island.track = dict(player="test", playing=True, title="测试曲目" * 25, artist="示例")

    def check_sources(self, *providers):
        self.assertEqual(self.config.enabled(), list(providers))
        self.assertEqual(state.Settings(self.directory).enabled(), list(providers))
        with patch.object(self.island, "start") as submit:
            self.island.activate("refresh")
            self.draw("quota")
            self.assertEqual([c.args[0] for c in submit.call_args_list], list(providers))
        self.island.navigate("mini")
        self.draw("mini")
        for provider, expected in (("codex", "16%"), ("agy", "83%")):
            if provider in providers:
                self.assertIn(expected, self.island.short_quota(provider))
        if len(providers) == 2:
            self.assertGreater(self.island.width(), 300)
        elif providers:
            self.assertLess(self.island.width(), 230)
        self.click("home", "home")
        self.assertIn("hardware", self.island.targets)
        # The footer buttons must not overwrite the main card hit areas.
        self.assertEqual(self.island.hit(QPointF(105, 169)).partition(":")[0], "quota")
        self.assertEqual(self.island.hit(QPointF(271, 169)).partition(":")[0], "quota")
        self.assertEqual(self.island.hit(QPointF(165, 265)).partition(":")[0], "hardware")
        self.click("quota", "quota")

    def test_two_sources_either_alone_and_saved_selection(self):
        self.island.navigate("quota")
        self.draw("quota")
        self.check_sources("codex", "agy")
        self.click("detect:agy", "quota")
        self.assertEqual(self.island.results["agy"].rows, ())
        self.check_sources("codex")
        self.click("detect:agy", "quota")
        self.island.results["agy"] = self.agy
        self.click("detect:codex", "quota")
        self.assertEqual(self.island.results["codex"].rows, ())
        self.check_sources("agy")

    def test_dual_off_compact_modes_and_reenable(self):
        self.island.reveal("quota")
        self.draw("quota")
        self.click("detect:codex", "quota")
        self.assertFalse(any(key.startswith("mode:") for key in self.island.targets))
        self.click("detect:agy", "quota")
        self.assertEqual(self.config.enabled(), [])
        self.click("mode:music", "quota")
        self.assertIn("至少", self.island.warning)
        self.assertEqual(self.config.selected(), ("music",))
        self.fill_metrics()
        for mode in ("music", "cpu", "ram", "gpu", "clock"):
            with self.subTest(mode=mode):
                previous, = self.config.selected()
                if mode != previous:
                    self.click("mode:" + mode, "quota")
                    self.click("mode:" + previous, "quota")
                saved = state.Settings(self.directory)
                self.assertEqual(saved.enabled(), [])
                self.assertEqual(saved["mode"], mode)
                self.assertEqual(saved.selected(), (mode,))
                self.island.navigate("mini")
                self.draw("mini")
                if mode == "clock":
                    self.assertRegex(self.island.mini_text(), r"^\d\d:\d\d$")
                else:
                    expected = {"music": "测试曲目", "cpu": "41%", "ram": "3.0 GiB", "gpu": "36%"}
                    self.assertIn(expected[mode], self.island.mini_text())
                self.click("home", "home")
                self.click("quota", "quota")
        self.click("detect:codex", "quota")
        self.assertEqual(self.config.enabled(), ["codex"])
        self.assertFalse(any(key.startswith("mode:") for key in self.island.targets))
        self.click("compact", "compact")
        self.click("mode:cpu", "compact")
        self.assertEqual(self.config.selected(), ("codex", "cpu"))
        self.assertEqual(self.config["mode"], "clock")
        self.assertNotIn("mode:agy", self.island.targets)
        self.assertNotIn("label:agy", self.island.targets)

    def test_late_results_do_not_overwrite_new_request(self):
        self.island.navigate("quota")
        self.draw("quota")
        old = self.island.jobs["agy"] = Event()
        self.click("detect:agy", "quota")
        self.assertTrue(old.is_set())
        self.assertNotIn("agy", self.island.jobs)
        self.island.finished.emit("agy", old, self.agy)
        self.draw("quota")
        self.assertFalse(self.island.results["agy"].rows)
        self.click("detect:agy", "quota")
        current = self.island.jobs["agy"] = Event()
        self.island.finished.emit("agy", old, self.agy)
        self.draw("quota")
        self.assertIs(self.island.jobs["agy"], current)
        self.assertFalse(self.island.results["agy"].rows)
        self.island.finished.emit("agy", current, self.agy)
        self.draw("quota")
        self.assertIs(self.island.results["agy"], self.agy)
        self.assertNotIn("agy", self.island.jobs)

    def test_wheel_changes_content_only_when_both_off(self):
        self.island.reveal("mini")
        self.config.update(codex=False, agy=False)
        self.island.navigate("mini")
        self.draw("mini")
        self.roll(-120)
        self.assertEqual(state.Settings(self.directory)["mode"], "cpu")
        self.draw("mini")
        self.roll(120)
        self.assertEqual(self.config["mode"], "music")
        self.config["codex"] = True
        self.roll(-120)
        self.draw("home")
        self.assertEqual(self.config["mode"], "music")

    def test_all_compact_combinations_and_pagination(self):
        self.fill_metrics()
        for detected in (False, True):
            self.config.update(codex=detected, agy=detected)
            choices = self.config.available()
            tested = 0
            for n in range(1, len(choices) + 1):
                for keys in combinations(choices, n):
                    with self.subTest(keys=keys, detected=detected):
                        tested += 1
                        self.assertTrue(self.config.set_modes(keys[::-1]))
                        self.config.save()
                        self.island.navigate("mini")
                        self.draw("mini")
                        self.assertEqual(state.Settings(self.directory).selected(), keys)
                        pages = (keys,)
                        if n > 5:
                            pages = (tuple(k for k in keys if k in ("codex", "agy", "music")),
                                     tuple(k for k in keys if k in ("cpu", "ram", "gpu", "clock")))
                        self.assertEqual(self.config.merged_pages(), pages)
                        self.assertEqual(self.config.visible_modes(), pages[0])
                        self.assertLessEqual(self.island.width(), 450)
                        if n == 1 or all(k in state.PROVIDERS for k in keys):
                            continue
                        for i, page in enumerate(pages):
                            if i:
                                self.roll(-120)
                                self.draw("mini")
                            self.assertEqual(self.island.page_marker(), f"{i+1}/2" if n>5 else "")
                            self.assertEqual(self.config.visible_modes(), page)
                            self.assertEqual(len(self.island.mini_text().split("  |  ")), len(page))
                            if all(k in state.PROVIDERS for k in page):
                                continue
                            width, cells = compact_layout(page)
                            self.assertEqual(self.island.width(), width + (30 if n>5 else 0))
                            self.assertLessEqual(self.island.width(), 450)
                            self.assertEqual(tuple(cell[0] for cell in cells), page)
                            right = 0
                            for key, left, space in cells:
                                self.assertGreater(left, right)
                                self.assertGreaterEqual(space, 45)
                                right = left + space
                            self.assertLess(right, width)
                        for key in keys:
                            self.roll(-120)
                            self.draw("mini")
                            self.assertEqual(self.config.visible_modes(), (key,))
                            self.assertEqual(self.config.selected(), keys)
                            self.assertEqual(self.island.page_marker(), "")
                        self.assertEqual(state.Settings(self.directory).visible_modes(), pages[0])
                        self.roll(-120)
                        self.draw("mini")
                        self.assertEqual(self.config.visible_modes(), pages[0])
                        self.roll(120)
                        self.assertEqual(self.config.visible_modes(), (keys[-1],))
            self.assertEqual(tested, 127 if detected else 31)

    def test_selection_survives_hover_and_detection_changes(self):
        self.config.update(codex=False, agy=False)
        self.config.set_modes(("ram", "cpu"))
        self.fill_metrics()
        self.island.navigate("mini")
        self.draw("mini")
        self.assertIn("57 °C", self.island.mini_text())
        self.assertIn("3.0 GiB", self.island.mini_text())
        self.roll(-120)
        self.island.leaveEvent(None)
        self.island.reveal("mini")
        self.draw("mini")
        self.assertEqual(self.config.visible_modes(), ("cpu",))
        self.click("home", "home")
        self.click("quota", "quota")
        self.click("detect:agy", "quota")
        self.click("compact", "compact")
        self.click("mode:gpu", "compact")
        self.click("mode:clock", "compact")
        self.click("mini", "mini")
        self.assertEqual(self.config.visible_modes(), ("agy", "gpu", "clock"))
        self.assertNotIn("°C", self.island.mini_text())
        self.roll(120)
        self.assertEqual(self.config.visible_modes(), ("clock",))
        self.click("home", "home")
        self.click("quota", "quota")
        self.click("detect:agy", "quota")
        self.assertEqual(self.config.visible_modes(), ("cpu", "ram"))
        self.click("detect:agy", "quota")
        self.assertEqual(self.config.visible_modes(), ("agy", "gpu", "clock"))

    def test_provider_label_dropdown_persistence_and_missing_row(self):
        self.island.navigate("quota")
        self.draw("quota")
        self.click("compact", "compact")
        for key in ("codex", "agy"):
            self.assertIn("label:"+key, self.island.targets)
            self.assertIn("mode:"+key, self.island.targets)
        self.click("mode:agy", "compact")
        self.assertEqual(self.config.selected(), ("codex",))
        desired = "Gemini 每周"
        choices = {}

        class Picker(QMenu):
            def exec(menu, at):
                choices.update({a.text(): a for a in menu.actions()})
                choices[desired].trigger()

        with patch("flowisland.ui.QMenu", Picker):
            self.click("label:agy", "compact")
        self.assertEqual(tuple(choices), ("自动", "Gemini 5 小时", "Gemini 每周"))
        self.assertEqual(state.Settings(self.directory)["agy_label"], desired)
        self.assertEqual(self.config.selected(), ("codex", "agy"))
        self.assertEqual(self.island.short_quota("agy", True), "Gemini 周 95%")
        self.assertIn("95%", self.island.short_quota("agy"))
        self.assertEqual(self.island.results["agy"].rows[0].percent(), "83%")
        self.island.results["agy"] = quota.Result(rows=(self.agy.rows[0],))
        self.draw("compact")
        self.assertIn("—", self.island.short_quota("agy"))
        self.assertNotIn("83%", self.island.short_quota("agy"))
        self.assertEqual(self.config["agy_label"], desired)
        menu = QMenu()
        self.island.label_menu(menu, "agy")
        self.assertTrue(menu.actions()[-1].isChecked())
        self.assertFalse(menu.actions()[-1].isEnabled())
        self.island.results["agy"] = quota.Result(rows=tuple(reversed(self.agy.rows)))
        self.assertIn("95%", self.island.short_quota("agy"))
        self.island.results["agy"] = self.agy
        menu.actions()[0].trigger()
        self.assertEqual(state.Settings(self.directory)["agy_label"], "")
        self.assertIn("83%", self.island.short_quota("agy"))
        self.click("mode:agy", "compact")
        self.click("mode:codex", "compact")
        self.assertIn("至少", self.island.warning)
        self.assertEqual(self.config.selected(), ("codex",))
        self.assertEqual(self.config.enabled(), ["codex", "agy"])
        self.click("quota", "quota")
        with patch.object(self.island, "start") as submit:
            self.island.refresh()
            self.assertEqual([c.args[0] for c in submit.call_args_list], ["codex", "agy"])
        self.click("mini", "mini")
        self.assertEqual(self.island.width(), 166)
        self.click("home", "home")
        self.assertEqual(self.island.results["agy"].rows[0].percent(), "83%")

    def test_right_click_menu_syncs_selection_and_labels(self):
        checked = {}
        class Menu(QMenu):
            def exec(menu, at):
                group = next(action.menu() for action in menu.actions() if action.text() == "收起时显示")
                actions = {action.text(): action for action in group.actions()}
                checked.update({name: (a.isChecked(), a.isEnabled()) for name, a in actions.items()})
                if "Codex" in actions:
                    actions["Codex 额度项"].menu().actions()[1].trigger()
                actions["CPU"].trigger()

        with patch("flowisland.ui.QMenu", Menu), patch.object(desktop, "autostart_enabled", return_value=False):
            self.island.menu(QPoint(0, 0))
            self.assertEqual(checked["Codex"], (True, True))
            self.assertEqual(self.config.selected(), ("codex", "agy", "cpu"))
            self.assertEqual(self.config["codex_label"], "Codex 每周")
            checked.clear()
            self.config.update(codex=False, agy=False)
            self.island.menu(QPoint(0, 0))
            self.assertNotIn("Codex", checked)
            self.assertEqual(checked["音乐"], (True, False))
            self.assertEqual(self.config.selected(), ("music", "cpu"))

    def test_mini_only_samples_information_on_the_visible_page(self):
        def submitted():
            with patch.object(self.island, "start") as submit:
                self.island.poll_visible()
            return {call.args[0]: call.args[2] for call in submit.call_args_list}

        self.assertFalse(submitted())
        self.config.set_modes(("cpu", "ram", "codex"))
        with patch.object(self.island.sampler, "sample") as sample:
            work = submitted()
            self.assertEqual(list(work), ["hardware"])
            work["hardware"](None)
            sample.assert_called_once_with(("cpu", "ram"))
        self.config.set_modes(("music", "clock"))
        self.assertEqual(list(submitted()), ["media"])
        self.config.set_modes(("clock",))
        self.assertFalse(submitted())
        self.config.set_modes(self.config.available())
        self.assertEqual(list(submitted()), ["media"])
        self.config.cycle(1)
        self.assertEqual(list(submitted()), ["hardware"])
        self.config.cycle(1)
        self.assertFalse(submitted())
        self.config.set_modes(("gpu", "music"))
        self.assertEqual(list(submitted()), ["hardware", "media"])
        self.island.files = [(1.0, "测试下载", 1024)]
        self.assertFalse(submitted())

    def test_pet_menu_does_not_intercept_input_and_suspends_when_hidden(self):
        island = self.island
        self.assertIsNone(island.pet_layer)
        choice = "萌宠"
        options = {}

        class Menu(QMenu):
            def exec(menu, at):
                actions = {a.text(): a for a in menu.actions()}
                options.clear()
                options.update({key: item.isChecked() for key, item in actions.items()})
                actions[choice].trigger()

        with patch("flowisland.ui.QMenu", Menu), patch.object(desktop, "autostart_enabled", return_value=False):
            island.menu(QPoint())
            self.draw("mini")
            self.assertFalse(options["萌宠"])
            self.assertNotIn("来场对打", options)
            self.assertTrue(state.Settings(self.directory)["pets"])
            layer = island.pet_layer
            self.assertTrue(layer.isVisible() and layer.timer.isActive())
            self.assertTrue(layer.windowFlags() & Qt.WindowType.WindowTransparentForInput)
            self.assertTrue(layer.windowFlags() & Qt.WindowType.WindowDoesNotAcceptFocus)
            self.assertTrue(layer.testAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents))
            self.click("home", "home")
            self.assertFalse(layer.isVisible())
            self.assertFalse(layer.timer.isActive())
            choice = "来场对打"
            with patch.object(type(layer.animation), "duel") as duel:
                island.menu(QPoint())
                self.draw("mini")
                self.assertTrue(options["萌宠"])
                duel.assert_called_once_with()
            self.assertTrue(layer.isVisible() and layer.timer.isActive())
            for obscured in (True, False):
                token = island.jobs["screen"] = Event()
                island.complete("screen", token, obscured)
                self.app.processEvents()
                self.assertEqual(layer.isVisible(), not obscured)
                self.assertEqual(layer.timer.isActive(), not obscured)
            choice = "萌宠"
            island.menu(QPoint())
            self.assertIsNone(island.pet_layer)
            self.assertFalse(state.Settings(self.directory)["pets"])

    def test_pet_follows_float_edges_and_stops_on_shutdown(self):
        island = self.island
        island.set_option("pets", True)
        layer = island.pet_layer
        for x, y in ((0., 0.), (.5, .5), (1., 1.)):
            self.config.update(position="float", x=x, y=y)
            island.layout_panel(False)
            self.draw("mini")
            shell = island.geometry().adjusted(1, 1, -1, -1)
            work = island.screen().availableGeometry()
            self.assertTrue(work.contains(layer.geometry()))
            self.assertEqual(layer.geometry(), shell.adjusted(-80, -120, 80, 120).intersected(work))
            self.assertEqual(layer.geometry().topLeft() + layer.origin, shell.topLeft())
            self.assertEqual(layer.metrics, (shell.width(), shell.height(),
                             shell.top()-work.top(), work.bottom()-shell.bottom(),
                             shell.left()-work.left(), work.right()-shell.right()))
        island.shutdown()
        self.assertFalse(layer.timer.isActive())
        self.assertFalse(layer.isVisible())

    def test_missing_pet_assets_leave_the_island_usable(self):
        with patch("flowisland.ui.PetLayer", side_effect=OSError("missing sprite")):
            self.island.set_option("pets", True)
        self.assertIsNone(self.island.pet_layer)
        self.assertFalse(state.Settings(self.directory)["pets"])
        self.assertIn("萌宠", self.island.warning)
        self.click("home", "home")

    def test_pet_settings_menu_controls_existing_layer_and_persists(self):
        island = self.island
        entries, commands = {}, {}

        class Menu(QMenu):
            def exec(menu, at):
                actions = {item.text(): item for item in menu.actions()}
                options = {item.text(): item for item in actions["萌宠设置"].menu().actions()}
                commands.clear()
                commands.update(actions)
                entries.update({name: item.isChecked() for name, item in options.items()})
                item = options[choice]
                if item.menu():
                    levels = {a.text(): a for a in item.menu().actions()}
                    entries[choice] = [k for k, v in levels.items() if v.isChecked()]
                    entries["levels"] = list(levels)
                    item = levels[level]
                item.trigger()

        with patch("flowisland.ui.QMenu", Menu), patch.object(desktop, "autostart_enabled", return_value=False):
            choice = "单人"
            island.menu(QPoint())
            self.assertTrue(entries["双人"])
            self.assertIsNone(island.pet_layer)
            island.set_option("pets", True)
            self.draw("mini")
            layer = island.pet_layer
            animation = layer.animation
            self.assertEqual(layer.options, (True, 100, 100, 100, False))
            self.assertEqual(layer.timer.interval(), 33)
            for choice, level in (("大小", "140%"), ("移动速度", "60%"), ("动作频率", "80%")):
                island.menu(QPoint())
                self.assertNotIn("来场对打", commands)
                self.assertEqual(entries["levels"], ["60%", "80%", "100%", "120%", "140%"])
                self.assertEqual(entries[choice], ["100%"])
            for choice in ("低功耗模式", "全屏自动隐藏"):
                island.menu(QPoint())
            self.assertEqual(layer.options, (True, 140, 60, 80, True))
            self.assertEqual(layer.timer.interval(), 83)
            for theme in state.THEMES:
                island.set_option("theme", theme)
                self.draw("mini")
                self.assertIs(island.pet_layer.animation, animation)
            saved = state.Settings(self.directory)
            self.assertTrue(saved["pet_solo"] and saved["pet_eco"])
            self.assertFalse(saved["pet_fullscreen"])
            self.assertEqual((saved["pet_size"], saved["pet_speed"], saved["pet_frequency"]),
                             (140, 60, 80))
            choice = "双人"
            island.menu(QPoint())
            self.assertTrue(entries["单人"])
            choice = "低功耗模式"
            island.menu(QPoint())
            self.assertIn("来场对打", commands)
            self.assertEqual(layer.timer.interval(), 33)
            self.assertIs(layer.animation, animation)
            self.assertEqual(layer.options, (False, 140, 60, 80, False))

    def test_pet_only_fullscreen_keeps_polling_and_never_leaves_orphans(self):
        island = self.island
        island.set_option("fullscreen", False)
        self.assertFalse(island.watch_fullscreen())
        island.set_option("pets", True)
        layer = island.pet_layer

        def screen(active):
            token = island.jobs["screen"] = Event()
            island.complete("screen", token, active)
            self.app.processEvents()

        screen(True)
        self.assertTrue(island.isVisible())
        self.assertFalse(layer.isVisible() or layer.timer.isActive())
        with patch.object(island, "offline", False), patch.object(island, "start") as start, \
                patch.object(state, "job", return_value={}):
            island.tick()
            self.assertIn("screen", [call.args[0] for call in start.call_args_list])
        screen(False)
        self.assertTrue(layer.isVisible() and layer.timer.isActive())
        island.set_option("pet_fullscreen", False)
        self.assertFalse(island.watch_fullscreen())
        screen(True)
        self.assertTrue(layer.isVisible())
        island.set_option("fullscreen", True)
        screen(True)
        self.assertFalse(island.isVisible() or layer.isVisible() or layer.timer.isActive())
        island.set_option("fullscreen", False)
        self.assertTrue(island.isVisible() and layer.isVisible())

    def test_cycle_through_pages_and_fold(self):
        self.island.files = [(1.0, "测试下载", 1024)]
        for page in ("home", "quota", "hardware", "downloads", "tools", "home"):
            self.island.cycle(1)
            self.draw(page)
        self.island.cycle(-1)
        self.draw("tools")
        self.island.activate("mini")
        self.draw("mini")
        self.click("home", "home")

    def test_task_is_separate_from_the_main_click(self):
        self.config.set_modes(self.config.available())
        self.island.task = {"value": 37, "title": "测试任务"}
        self.island.navigate("mini")
        self.draw("mini")
        self.click("task", "task")
        self.click("mini", "mini")
        self.click("home", "home")


if __name__ == "__main__":
    unittest.main()

"""Qt window, input handling and background tasks. UI state is owned by the GUI thread."""
from __future__ import annotations

import threading
import time
from pathlib import Path

from PyQt6.QtCore import (QEasingCurve, QPropertyAnimation, QRect, QStandardPaths,
                          QTimer, Qt, pyqtSignal)
from PyQt6.QtGui import QAction, QCursor
from PyQt6.QtWidgets import (QApplication, QFileDialog, QMenu, QMessageBox,
                              QSystemTrayIcon, QWidget)

from . import desktop, quota, state, system
from .pet_layer import PetLayer
from .view import View


class Island(View, QWidget):
    finished = pyqtSignal(str, object, object)
    progress = pyqtSignal(object, int)

    def __init__(self, settings, offline=False):
        flags = (Qt.WindowType.Tool | Qt.WindowType.FramelessWindowHint |
                 Qt.WindowType.WindowStaysOnTopHint)
        super().__init__(None, flags)
        self.pet_layer = None
        self.duel_pending = False
        self.setWindowTitle("FlowIsland")
        self.setAttribute(Qt.WidgetAttribute.WA_TranslucentBackground)
        self.setAttribute(Qt.WidgetAttribute.WA_ShowWithoutActivating)
        self.setMouseTracking(True)
        self.settings = settings
        self.offline = offline
        self.page, self.offset = "mini", 0
        self.targets, self.hover, self.pressed = {}, "", None
        self.dragging = self.menu_open = self.stopping = False
        self.hidden = self.obscured = self.fullscreen_active = False
        self.animation = QPropertyAnimation(self, b"geometry", self)
        self.animation.setDuration(165)
        self.animation.setEasingCurve(QEasingCurve.Type.OutCubic)
        self.goal = QRect()
        self.jobs, self.due = {}, {}
        self.results = {p: quota.Result() for p in state.PROVIDERS}
        self.sampler = system.Sampler()
        self.sensor_data, self.track, self.task = {}, {}, {}
        self.files, self.gpu = [], 0
        self.install_note = self.warning = ""
        self.warning_until = 0
        self.finished.connect(self.complete)
        self.progress.connect(self.install_progress)
        self.timer = QTimer(self)
        self.timer.timeout.connect(self.tick)
        self.tray = None
        if not offline:
            app = QApplication.instance()
            self.watch_screens()
            app.screenAdded.connect(self.watch_screens)
            app.screenRemoved.connect(self.reposition)
            app.primaryScreenChanged.connect(self.reposition)
            if QSystemTrayIcon.isSystemTrayAvailable():
                self.tray = QSystemTrayIcon(app.windowIcon(), self)
                self.tray.setToolTip("FlowIsland")
                self.tray.activated.connect(self.tray_click)
                self.tray.show()
            self.timer.start(500)

    def watch_screens(self, screen=None):
        for item in [screen] if screen else QApplication.screens():
            item.availableGeometryChanged.connect(self.reposition)
        self.reposition()

    def reposition(self, *_):
        if self.isVisible() and not self.dragging:
            self.layout_panel(False)
            self.sync_pets()

    def save(self):
        try:
            self.settings.save()
        except OSError:
            self.warn("偏好设置无法写入")

    def warn(self, text):
        self.warning, self.warning_until = text, time.monotonic() + 4
        self.update()

    def reveal(self, page="mini"):
        self.hidden = self.obscured = False
        self.navigate(page)
        self.show()
        self.raise_()

    def navigate(self, page):
        self.page, self.offset, self.hover = page, 0, ""
        self.due["hardware"] = self.due["media"] = 0
        self.tick()
        self.layout_panel()
        self.sync_pets()
        self.update()

    def sync_pets(self):
        enabled = self.settings["pets"] and not self.stopping
        pet_id = self.settings["pet_id"]
        if not self.can_duel():
            self.duel_pending = False
        if self.pet_layer and (not enabled or self.pet_layer.pet_id != pet_id):
            self.pet_layer.hide()
            self.pet_layer.deleteLater()
            self.pet_layer = None
        if not enabled:
            self.duel_pending = False
            return
        # Don't draw over cards during the animated fold back to the capsule.
        if (self.hidden or self.pets_obscured() or not self.isVisible() or self.isMinimized()
                or self.page != "mini" or self.height() != self.panel_size()[1]):
            if self.pet_layer:
                self.pet_layer.hide()
            return
        if self.pet_layer is None:
            try:
                self.pet_layer = PetLayer(self, pet_id)
            except (ImportError, OSError, ValueError):
                self.pet_error()
                return
            self.pet_layer.failed.connect(self.pet_error, Qt.ConnectionType.QueuedConnection)
        self.pet_layer.follow()
        if self.duel_pending:
            self.duel_pending = False
            self.pet_layer.animation.duel()

    def pet_error(self):
        self.settings["pets"] = False
        self.sync_pets()
        self.save()
        message = "萌宠资源无法加载，已关闭萌宠显示。请检查安装文件。"
        if self.tray and self.tray.supportsMessages():
            self.tray.showMessage("FlowIsland", message, QSystemTrayIcon.MessageIcon.Warning, 3000)
        else:
            self.warn(message)

    def can_duel(self):
        return self.settings["pets"] and self.settings["pet_id"] == "spider-duo" and not self.settings["pet_solo"]

    def duel(self):
        if self.can_duel() and not self.pets_obscured():
            self.duel_pending = True
            self.reveal()

    def showEvent(self, event):
        self.sync_pets()

    def hideEvent(self, event):
        if self.pet_layer:
            self.pet_layer.hide()

    def moveEvent(self, event):
        self.sync_pets()

    def resizeEvent(self, event):
        self.sync_pets()

    def layout_panel(self, animate=True):
        if self.dragging:
            return
        screen = next((s for s in QApplication.screens() if s.name() == self.settings["screen"]),
                      QApplication.primaryScreen())
        area = screen.availableGeometry()
        w, h = self.panel_size()
        left, top = state.position(area.getRect(), (w, h), self.settings)
        target = QRect(left, top, w, h)
        if target == self.goal and (self.animation.state().value or self.geometry() == target):
            return
        self.animation.stop()
        self.goal = target
        if animate and self.isVisible() and self.settings["motion"]:
            self.animation.setStartValue(self.geometry())
            self.animation.setEndValue(target)
            self.animation.start()
        else:
            self.setGeometry(target)

    def start(self, key, period, work, force=False):
        if self.offline or self.stopping or key in self.jobs:
            return
        now = time.monotonic()
        if not force and now < self.due.get(key, 0):
            return
        self.due[key] = now + period
        token = self.jobs[key] = threading.Event()

        def run():
            try:
                result = work(token)
            except Exception as exc:
                result = exc
            if not self.stopping:
                try:
                    self.finished.emit(key, token, result)
                except RuntimeError:
                    pass  # The Qt window has already closed.
        threading.Thread(target=run, daemon=True, name="FlowIsland-" + key).start()

    def cancel(self, key):
        token = self.jobs.pop(key, None)
        if token:
            token.set()
        self.due.pop(key, None)

    def refresh(self, force=False):
        for provider in self.settings.enabled():
            if provider == "agy" and "install" in self.jobs:
                continue
            path = self.settings[provider + "_path"]
            self.start(provider, 300, lambda stop, p=provider, f=path: quota.read(p, f, stop), force)

    def watch_fullscreen(self):
        return self.settings["fullscreen"] or (self.settings["pets"] and self.settings["pet_fullscreen"])

    def pets_obscured(self):
        return self.obscured or (self.fullscreen_active and self.settings["pet_fullscreen"])

    def apply_fullscreen(self, active):
        # One desktop probe serves both switches. The island may remain visible
        # while its companion sleeps, but never the other way around.
        self.fullscreen_active = active and self.watch_fullscreen()
        hide = self.fullscreen_active and self.settings["fullscreen"] and self.page == "mini"
        if self.obscured != hide and not self.hidden:
            self.obscured = hide
            self.setVisible(not hide)
        self.sync_pets()

    def tick(self):
        if self.stopping or self.offline or self.hidden:
            return
        if self.watch_fullscreen() and self.page == "mini" and not self.menu_open:
            self.start("screen", 2, lambda _: desktop.is_fullscreen())
        if self.obscured:
            return
        self.refresh()
        self.poll_visible()
        if self.settings["downloads"] and self.page in ("home", "mini", "downloads"):
            directory = QStandardPaths.writableLocation(QStandardPaths.StandardLocation.DownloadLocation)
            if directory:
                self.start("downloads", 3, lambda _: state.downloads(directory))
        self.task = state.job()
        if self.warning and time.monotonic() > self.warning_until:
            self.warning = ""
        self.layout_panel()
        self.update()

    def poll_visible(self):
        compact = self.page == "mini" and not (self.files and self.settings["downloads"])
        modes = self.settings.visible_modes() if compact else ()
        hardware = tuple(k for k in modes if k in ("cpu", "ram", "gpu"))
        if self.page in ("home", "hardware"):
            self.start("hardware", 1, lambda _: self.sampler.sample())
        elif hardware:
            self.start("hardware", 1, lambda _: self.sampler.sample(hardware))
        if self.settings["music"] and (self.page == "home" or "music" in modes):
            self.start("media", 1.5, lambda _: system.media())

    def complete(self, key, token, result):
        if self.stopping or self.jobs.get(key) is not token:
            return
        self.jobs.pop(key)
        failed = isinstance(result, Exception)
        if key in state.PROVIDERS:
            if self.settings[key]:
                self.results[key] = quota.Result(error="查询失败，请检查组件和登录状态") if failed else result
        elif key == "hardware" and not failed:
            self.sensor_data = result
            self.gpu = self.gpu % max(1, len(result["gpus"]))
        elif key == "media":
            self.track = {} if failed else result
        elif key == "control":
            if failed or not result:
                self.warn("播放器未响应")
            self.cancel("media")
            self.due["media"] = 0
            QTimer.singleShot(160, self.tick)
        elif key == "downloads":
            self.files = [] if failed else result
        elif key == "screen":
            if self.page == "mini" and not self.hidden and not self.dragging and not self.menu_open:
                self.apply_fullscreen(bool(not failed and result))
        elif key == "install":
            if failed:
                from .installer import InstallError
                self.install_note = str(result) if isinstance(result, InstallError) else "组件安装未完成"
            else:
                self.install_note = "已安装，按需在额度页开启检测"
                if self.settings["agy"]:
                    self.settings["agy_path"] = ""
                    self.save()
                    self.due["agy"] = 0
                    self.refresh()
        self.layout_panel()
        self.update()

    def toggle_source(self, provider):
        self.settings[provider] = not self.settings[provider]
        self.settings.compact_page = 0
        self.save()
        self.offset = 0
        self.cancel(provider)
        self.results[provider] = quota.Result()
        if self.settings[provider]:
            self.refresh()
        self.layout_panel()
        self.update()

    def choose_mode(self, key):
        if key not in self.settings.available():
            return
        if not self.settings.toggle_mode(key):
            self.warn("请至少保留一项收起时显示的内容")
            return
        self.mode_changed(True)

    def label_menu(self, menu, provider):
        saved = self.settings[provider + "_label"]
        labels = dict.fromkeys(row.label for row in self.results[provider].rows)
        for value in ("", *labels):
            action = menu.addAction(value.replace("&", "&&") or "自动")
            action.setCheckable(True)
            action.setChecked(saved == value)
            action.triggered.connect(lambda checked=False, label=value: self.choose_label(provider, label))
        if saved and saved not in labels:
            missing = menu.addAction(saved.replace("&", "&&") + "（暂无数据）")
            missing.setCheckable(True)
            missing.setChecked(True)
            missing.setEnabled(False)

    def choose_label(self, provider, value):
        if provider not in self.settings.enabled():
            return
        if value and provider not in self.settings.selected():
            self.settings.toggle_mode(provider)
        self.settings[provider + "_label"] = value
        self.settings.compact_page = 0
        self.mode_changed(True)

    def open_labels(self, provider):
        menu = QMenu(self)
        self.menu_open = True
        try:
            self.label_menu(menu, provider)
            corner = self.targets["label:" + provider].bottomLeft().toPoint()
            menu.exec(self.mapToGlobal(corner))
        finally:
            self.menu_open = False
            menu.deleteLater()

    def mode_changed(self, persist):
        if persist:
            self.save()
        self.due["hardware"] = self.due["media"] = 0
        self.tick()
        self.layout_panel()
        self.update()

    def choose_path(self, provider, auto=False):
        name = ""
        if not auto:
            self.menu_open = True
            try:
                name, _ = QFileDialog.getOpenFileName(self, "选择可信的 " + provider + " 可执行文件",
                                                       str(Path.home()), provider + " (" + provider + " " + provider + ".js)")
            finally:
                self.menu_open = False
            if not name:
                return
            if not quota.discover(provider, name):
                self.warn("路径无效，请检查程序名称和执行权限")
                return
        self.settings[provider + "_path"] = name
        self.save()
        self.cancel(provider)
        self.results[provider] = quota.Result()
        self.refresh()
        self.update()

    def install_progress(self, token, value):
        if self.jobs.get("install") is token:
            self.install_note = f"正在下载并校验  {value}%"
            self.update()

    def install_cli(self):
        if "install" in self.jobs:
            self.jobs["install"].set()
            self.install_note = "正在取消…"
            return
        if self.offline:
            return
        from .installer import install_agy

        def download(stop):
            return install_agy(stop, lambda value: self.progress.emit(stop, value))
        self.install_note = "正在连接官方下载源…"
        self.cancel("agy")
        self.start("install", 0, download, True)
        self.update()

    def shutdown(self):
        self.stopping = True
        self.timer.stop()
        self.sync_pets()
        for token in self.jobs.values():
            token.set()
        if self.tray:
            self.tray.hide()

    def tray_click(self, reason):
        if reason == QSystemTrayIcon.ActivationReason.Context:
            self.menu(QCursor.pos())
        elif reason == QSystemTrayIcon.ActivationReason.Trigger:
            if self.isVisible():
                self.hidden = True
                self.hide()
            else:
                self.reveal()

    def set_option(self, key, value):
        self.settings[key] = value
        if key == "music" and not value:
            self.cancel("media")
            self.track = {}
        if key == "downloads" and not value:
            self.cancel("downloads")
            self.files = []
        if key in ("pets", "pet_fullscreen", "fullscreen"):
            self.due["screen"] = 0
            self.apply_fullscreen(self.fullscreen_active)
        elif key.startswith("pet_"):
            self.sync_pets()
        self.save()
        self.tick()
        self.layout_panel()
        self.update()

    def menu(self, at):
        self.menu_open = True
        menu = QMenu(self)

        def action(parent, label, fn, selected=None):
            item = QAction(label, parent)
            if selected is not None:
                item.setCheckable(True)
                item.setChecked(selected)
            item.triggered.connect(lambda checked=False: fn())
            parent.addAction(item)
            return item
        try:
            if self.tray:
                action(menu, "隐藏灵动岛" if self.isVisible() else "显示灵动岛",
                       lambda: self.tray_click(QSystemTrayIcon.ActivationReason.Trigger))
            for key, label in (("home", "打开总览"), ("quota", "剩余额度"), ("hardware", "硬件监控"),
                               ("tools", "组件管理"), ("downloads", "下载活动")):
                action(menu, label, lambda k=key: self.reveal(k))
            menu.addSeparator()
            for key, title, values in (("position", "顶部位置", state.POSITIONS),
                                       ("theme", "外观", state.THEMES)):
                group = menu.addMenu(title)
                for value, label in values.items():
                    action(group, label, lambda k=key, v=value: self.set_option(k, v), self.settings[key] == value)
            action(menu, "萌宠", lambda: self.set_option("pets", not self.settings["pets"]),
                   self.settings["pets"])
            pets = menu.addMenu("萌宠设置")
            if len(state.PETS) > 1:
                group = pets.addMenu("选择萌宠")
                for value, label in state.PETS.items():
                    action(group, label, lambda v=value: self.set_option("pet_id", v),
                           value == self.settings["pet_id"])
            for solo, title in ((True, "单人"), (False, "双人")):
                action(pets, title, lambda v=solo: self.set_option("pet_solo", v),
                       solo == self.settings["pet_solo"])
            pets.addSeparator()
            for key, title in state.PET_LEVEL_NAMES.items():
                group = pets.addMenu(title)
                for level in state.PET_LEVELS:
                    action(group, f"{level}%", lambda k=key, v=level: self.set_option(k, v),
                           self.settings[key] == level)
            pets.addSeparator()
            for key, label in (("pet_fullscreen", "全屏自动隐藏"), ("pet_eco", "低功耗模式")):
                action(pets, label, lambda k=key: self.set_option(k, not self.settings[k]), self.settings[key])
            if self.can_duel():
                action(menu, "来场对打", self.duel).setEnabled(not self.pets_obscured())
            displays = menu.addMenu("显示器")
            action(displays, "跟随主屏", lambda: self.set_option("screen", ""), not self.settings["screen"])
            for screen in QApplication.screens():
                name = screen.name()
                action(displays, name or "主屏", lambda n=name: self.set_option("screen", n),
                       name == self.settings["screen"])
            group = menu.addMenu("收起时显示")
            group.addAction("可多选 · 至少一项").setEnabled(False)
            selected = self.settings.selected()
            for value in self.settings.available():
                label = state.PROVIDERS.get(value) or state.MODES[value]
                choice = action(group, label, lambda k=value: self.choose_mode(k), value in selected)
                choice.setEnabled(selected != (value,))
            if self.settings.enabled():
                group.addSeparator()
                for provider in self.settings.enabled():
                    self.label_menu(group.addMenu(state.PROVIDERS[provider] + " 额度项"), provider)
            for key, label in (("music", "媒体播放"), ("downloads", "下载文件夹活动"),
                               ("fullscreen", "全屏自动隐藏"), ("motion", "窗口动画")):
                action(menu, label, lambda k=key: self.set_option(k, not self.settings[k]), self.settings[key])
            action(menu, "登录时启动", self.toggle_autostart, desktop.autostart_enabled())
            menu.addSeparator()
            action(menu, "退出 FlowIsland", QApplication.quit)
            menu.exec(at)
        finally:
            self.menu_open = False
            menu.deleteLater()

    def toggle_autostart(self):
        try:
            desktop.set_autostart(not desktop.autostart_enabled())
        except OSError as error:
            QMessageBox.warning(self, "登录时启动", str(error))

    def mousePressEvent(self, event):
        if event.button() == Qt.MouseButton.RightButton:
            self.menu(event.globalPosition().toPoint())
        elif event.button() == Qt.MouseButton.LeftButton:
            self.animation.stop()
            self.pressed = (event.globalPosition().toPoint(), self.pos(), self.hit(event.position()))

    def mouseMoveEvent(self, event):
        at = event.globalPosition().toPoint()
        if self.pressed:
            start, base, key = self.pressed
            delta = at - start
            if (not key or key == "home") and self.settings["position"] == "float":
                if not self.dragging and delta.manhattanLength() > QApplication.startDragDistance():
                    self.dragging = True
                    if self.windowHandle() and QApplication.platformName().startswith("wayland"):
                        self.windowHandle().startSystemMove()
                if self.dragging:
                    target = QApplication.screenAt(at) or self.screen()
                    rect = target.availableGeometry()
                    pos = base + delta
                    self.move(max(rect.left(), min(rect.right() - self.width() + 1, pos.x())),
                              max(rect.top(), min(rect.bottom() - self.height() + 1, pos.y())))
            return
        hover = self.hit(event.position())
        if hover != self.hover:
            self.hover = hover
            self.setCursor(Qt.CursorShape.PointingHandCursor if hover else Qt.CursorShape.ArrowCursor)
            self.update()

    def leaveEvent(self, event):
        self.hover = ""
        self.update()

    def mouseReleaseEvent(self, event):
        if event.button() != Qt.MouseButton.LeftButton or not self.pressed:
            return
        start, _, key = self.pressed
        self.pressed = None
        diff = event.globalPosition().toPoint() - start
        if self.dragging:
            self.dragging = False
            screen = QApplication.screenAt(self.geometry().center()) or self.screen()
            area = screen.availableGeometry()
            self.settings.update(screen=screen.name(),
                x=max(0., min(1., (self.x()+self.width()/2-area.left()) / area.width())),
                y=max(0., min(1., (self.y()-area.top()) / area.height())))
            self.save()
            self.layout_panel(False)
        elif diff.manhattanLength() < 10 and key == self.hit(event.position()):
            self.activate(key)
        elif not key and abs(diff.y()) > 30:
            self.navigate("mini" if diff.y() < 0 else "home")
        elif not key and abs(diff.x()) > 40:
            self.cycle(1 if diff.x() < 0 else -1)
        else:
            self.layout_panel()

    def wheelEvent(self, event):
        delta = event.angleDelta().y() or event.pixelDelta().y()
        if not delta or self.pressed:
            return
        now = time.monotonic()
        if now - getattr(self, "last_wheel", 0) < .16:
            return
        self.last_wheel = now
        step = 1 if delta < 0 else -1
        if self.page == "mini" and self.settings.wheel_modes():
            self.mode_changed(self.settings.cycle(step))
        elif self.page == "compact":
            return
        elif self.page in ("quota", "downloads") and self.max_offset():
            self.offset = min(self.max_offset(), max(0, self.offset + step * 52))
            self.update()
        else:
            self.cycle(step)

    def cycle(self, step):
        pages = ("home", "quota", "hardware", "downloads", "tools")
        current = pages.index(self.page) if self.page in pages else (-1 if step > 0 else 0)
        self.navigate(pages[(current + step) % len(pages)])

    def activate(self, key):
        group, _, arg = key.partition(":")
        if group in ("home", "quota", "hardware", "tools", "downloads", "mini", "task", "compact"):
            self.navigate(group)
        elif group == "menu":
            self.menu(QCursor.pos())
        elif group == "refresh":
            self.refresh(True)
        elif group == "detect":
            self.toggle_source(arg)
        elif group == "mode":
            self.choose_mode(arg)
        elif group == "label" and arg in self.settings.enabled():
            self.open_labels(arg)
        elif group == "switch":
            self.gpu = (self.gpu + 1) % max(1, len(self.sensor_data.get("gpus", [])))
        elif group in ("path", "auto"):
            self.choose_path(arg, group == "auto")
        elif group == "install":
            self.install_cli()
        elif group == "media" and self.track:
            player = self.track["player"]
            self.start("control", 0, lambda _: system.media_control(player, arg))
        self.update()

    def changeEvent(self, event):
        super().changeEvent(event)
        if (event.type() == event.Type.ActivationChange and not self.isActiveWindow()
                and not getattr(self, "menu_open", True) and not self.offline and not self.dragging
                and self.page != "mini" and not self.stopping):
            self.navigate("mini")

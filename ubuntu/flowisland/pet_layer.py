"""Click-through companion for the compact window, in Qt logical pixels."""
from __future__ import annotations

import time

from PyQt6.QtCore import QTimer, Qt, pyqtSignal
from PyQt6.QtGui import QPainter
from PyQt6.QtWidgets import QApplication, QWidget


class PetLayer(QWidget):
    failed = pyqtSignal()

    def __init__(self, owner, pet_id):
        from .pet_animation import PetAnimation
        animation = PetAnimation(pet_id)
        flags = (Qt.WindowType.Tool | Qt.WindowType.FramelessWindowHint |
                 Qt.WindowType.WindowStaysOnTopHint | Qt.WindowType.WindowDoesNotAcceptFocus |
                 Qt.WindowType.WindowTransparentForInput)
        super().__init__(owner, flags)
        self.setAttribute(Qt.WidgetAttribute.WA_TranslucentBackground)
        self.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents)
        self.setAttribute(Qt.WidgetAttribute.WA_ShowWithoutActivating)
        self.setAttribute(Qt.WidgetAttribute.WA_QuitOnClose, False)
        self.pet_id = pet_id
        self.animation = animation
        self.options = None
        self.elapsed = 0.
        self.timer = QTimer(self)
        self.timer.timeout.connect(self.update)

    def follow(self):
        owner = self.parentWidget()
        settings = owner.settings
        options = (settings["pet_solo"], settings["pet_size"], settings["pet_speed"],
                   settings["pet_frequency"], settings["pet_eco"])
        if self.options != options:
            self.animation.configure(*options)
            self.timer.setInterval(round(1000 / (12 if settings["pet_eco"] else 30)))
            self.options = options
        shell = owner.shell_rect().translated(owner.geometry().topLeft())
        screen = QApplication.screenAt(shell.center()) or owner.screen()
        area = screen.availableGeometry()
        # The renderer needs the actual work-area margins, not the overlay's padding.
        bounds = shell.adjusted(-80, -120, 80, 120).intersected(area)
        if bounds.isEmpty():
            self.hide()
            return
        self.origin = shell.topLeft() - bounds.topLeft()
        self.metrics = (shell.width(), shell.height(),
                        max(0, shell.top() - area.top()), max(0, area.bottom() - shell.bottom()),
                        max(0, shell.left() - area.left()), max(0, area.right() - shell.right()))
        if self.screen() != screen:
            self.setScreen(screen)
        if self.geometry() != bounds:
            self.setGeometry(bounds)
        if not self.isVisible():
            self.show()
        self.update()

    def showEvent(self, event):
        self.started = time.monotonic()
        self.timer.start()

    def hideEvent(self, event):
        self.timer.stop()
        self.elapsed += time.monotonic() - self.started

    def paintEvent(self, event):
        painter = QPainter(self)
        try:
            painter.setRenderHint(QPainter.RenderHint.Antialiasing)
            painter.setRenderHint(QPainter.RenderHint.SmoothPixmapTransform)
            painter.translate(self.origin)
            seconds = self.elapsed + time.monotonic() - self.started
            self.animation.draw(painter, seconds, *self.metrics)
        except (OSError, ValueError):
            self.timer.stop()
            self.failed.emit()
        finally:
            painter.end()

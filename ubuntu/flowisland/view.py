"""Resolution-independent painting for the compact island and detail panels."""
from __future__ import annotations

import math
import time

from PyQt6.QtCore import QPointF, QRectF, Qt
from PyQt6.QtGui import (QColor, QFont, QFontMetrics, QLinearGradient, QPainter,
                         QPainterPath, QPen, QPolygonF)

from . import state

MINT = "#86f6dc"
LILAC = "#c7baff"
BLUE = "#88d7ff"
SUB = "#d1dcec"
WHITE = "#f8fbff"
WARN = "#ffca95"
CARD = "#1bffffff"
RULE = "#2cffffff"
COLOR = {"codex": MINT, "agy": LILAC}
MODE_COLOR = {**COLOR, "music": "#ffccad", "cpu": "#a2e8b2", "ram": "#f9b6e6", "gpu": BLUE, "clock": WHITE}
SINGLE_WIDTH = {"music": 238, "cpu": 210, "ram": 231, "gpu": 210, "clock": 112}
PAIR_WIDTH = {"codex": 146, "agy": 180, "music": 198, "cpu": 165, "ram": 178, "gpu": 165, "clock": 66}
SHORT_WIDTH = {"codex": 103, "agy": 108, "music": 148, "cpu": 71, "ram": 73, "gpu": 71, "clock": 48}
FIVE_WIDTH = {**SHORT_WIDTH, "codex": 90, "agy": 95}


def compact_layout(modes):
    """Use stable cell widths. Only track titles flex, so live data never shifts the strip."""
    widths = {2: PAIR_WIDTH, 5: FIVE_WIDTH}.get(len(modes), SHORT_WIDTH)
    padding = 8 if len(modes) == 5 and any(k in COLOR for k in modes) else 14
    total = sum(widths[k] for k in modes) + padding * (len(modes) + 1)
    left, cells = padding, []
    for key in modes:
        width = widths[key] - (max(0, total - 450) if key == "music" else 0)
        cells.append((key, left, width))
        left += width + padding
    return left, cells


def percent(value):
    return f"{value:.0f}%" if value is not None else "—"


def degrees(value):
    return f"{value:g} °C" if value is not None else "—"


def memory(value):
    return f"{value / 2**30:.1f} GiB" if value is not None else "—"


def mem_stats(data):
    used, total = data.get("ram_used"), data.get("ram_total")
    return (100 * used / total if total and used is not None else None,
            f"{memory(used)}  /  {memory(total)}" if total else memory(used))


def reset_text(stamp):
    if not stamp:
        return "未给出时间"
    try:
        return time.strftime("%m/%d %H:%M", time.localtime(stamp))
    except (ValueError, OverflowError, OSError):
        return "—"


class View:
    def current_gpu(self):
        cards = self.sensor_data.get("gpus") or []
        return cards[self.gpu % len(cards)] if cards else {}

    def short_quota(self, name, brief=False):
        result = self.results[name]
        saved = self.settings[name + "_label"]
        row = next((r for r in result.rows if not saved or r.label == saved), None)
        label = row.label if row else saved
        value = row.percent() if row else "…" if not saved and name in self.jobs else "—"
        title = label.replace("每周", "周").replace(" 小时", "h").replace(" 分钟", "m")
        if name == "agy":
            title = title.replace("Claude / GPT", "Claude")
            if not brief or not title:
                title = "AG " + title
        return (title.strip() or state.PROVIDERS[name]) + " " + value

    def mini_text(self, mode=None, brief=False):
        if mode is None:
            modes = self.settings.visible_modes()
            return "  |  ".join(self.mini_text(key, len(modes) > 2) for key in modes)
        if mode in state.PROVIDERS:
            return self.short_quota(mode, brief)
        data = self.sensor_data
        if mode == "clock":
            return time.strftime("%H:%M")
        if mode == "music":
            return self.track.get("title") or ("暂无播放" if self.settings["music"] else "媒体已关闭")
        if mode == "ram":
            if brief:
                return "内存 " + percent(mem_stats(data)[0])
            return f"内存  {percent(mem_stats(data)[0])}   ·   {memory(data.get('ram_used'))}"
        item = self.current_gpu() if mode == "gpu" else data
        load = item.get("percent" if mode == "gpu" else "cpu_percent")
        if brief:
            return state.MODES[mode] + " " + percent(load)
        temp = item.get("temp" if mode == "gpu" else "cpu_temp")
        return f"{state.MODES[mode]}  {percent(load)}" + ("   ·   " + degrees(temp) if temp is not None else "")

    def quota_size(self):
        return sum(31 + 29 * max(1, len(self.results[p].rows)) for p in self.settings.enabled())

    def max_offset(self):
        if self.page == "downloads":
            return max(0, len(self.files) * 44 - 220)
        return max(0, self.quota_size() - 235)

    def panel_size(self):
        enabled = self.settings.enabled()
        if self.page == "mini":
            modes = self.settings.visible_modes()
            if self.files and self.settings["downloads"]:
                width = 310
            elif all(k in state.PROVIDERS for k in modes):
                width = 322 if len(modes) == 2 else 166 if modes[0] == "codex" else 198
            else:
                width = SINGLE_WIDTH[modes[0]] if len(modes) == 1 else compact_layout(modes)[0]
            if self.page_marker():
                width += 30
            return width + (42 if self.task else 0), 38
        if self.page == "compact":
            return 404, 234 + 46 * len(enabled)
        if self.page == "quota":
            inner = min(235, max(72, self.quota_size())) if enabled else 110
            return 404, 160 + inner
        return 404, {"home": 396, "hardware": 381, "downloads": 344, "tools": 416, "task": 211}[self.page]

    def hit(self, pos):
        return next((k for k, r in reversed(list(self.targets.items())) if r.contains(QPointF(pos))), "")

    def box(self, x, y, w, h, radius=12, color=CARD, edge=None, key=""):
        rect = QRectF(x, y, w, h)
        if key:
            self.targets[key] = rect
        self.p.setPen(QPen(QColor(edge), 1) if edge else Qt.PenStyle.NoPen)
        self.p.setBrush(QColor(color) if isinstance(color, str) else color)
        self.p.drawRoundedRect(rect, radius, radius)
        if key and key == self.hover and self.page != "mini":
            self.p.setPen(Qt.PenStyle.NoPen)
            self.p.setBrush(QColor("#16ffffff"))
            self.p.drawRoundedRect(rect, radius, radius)

    def text(self, x, y, width, height, value, size=13, color=WHITE, bold=False, align="left"):
        font = QFont(self.font())
        font.setPixelSize(size)
        if bold:
            font.setWeight(QFont.Weight.DemiBold)
        self.p.setFont(font)
        self.p.setPen(QColor(color))
        content = QFontMetrics(font).elidedText(str(value), Qt.TextElideMode.ElideRight, int(width))
        flags = {"center": Qt.AlignmentFlag.AlignHCenter, "left": Qt.AlignmentFlag.AlignLeft,
                 "right": Qt.AlignmentFlag.AlignRight}
        self.p.drawText(QRectF(x, y, width, height), flags[align] | Qt.AlignmentFlag.AlignVCenter, content)

    def line(self, x, y, x2, y2, color=RULE, width=1):
        self.p.setPen(QPen(QColor(color), width, Qt.PenStyle.SolidLine, Qt.PenCapStyle.RoundCap))
        self.p.drawLine(QPointF(x, y), QPointF(x2, y2))

    def meter(self, x, y, w, value, color, h=4):
        self.box(x, y, w, h, h/2, "#31ffffff")
        if value is not None and value > 0:
            self.box(x, y, min(w, max(h, w * value / 100)), h, h/2, color)

    def button(self, key, x, y, w, label, active=False, color=WHITE):
        self.box(x, y, w, 29, 14, MINT if active else CARD, key=key)
        self.text(x+3, y, w-6, 29, label, 12, "#153446" if active else color, active, "center")

    def wave(self, x, y, color=MINT):
        for i, h in enumerate((6, 14, 19, 10, 15, 7)):
            self.box(x + 4*i, y - h/2, 2.4, h, 1.2, color)

    def header(self, name, secondary=""):
        self.text(20, 14, 98, 31, name, 19, WHITE, True)
        self.text(121 if len(name)>2 else 78, 18, 168, 25, secondary, 12, SUB)
        self.box(355, 15, 29, 29, 15, CARD, key="mini")
        self.line(364, 32, 369.5, 26.5, WHITE, 1.4)
        self.line(369.5, 26.5, 375, 32, WHITE, 1.4)

    def footer(self, right="tools", label="组件管理", center=""):
        y = self.h - 46
        self.line(20, y-8, self.w-20, y-8)
        self.button("home", 20, y, 82, "返回总览")
        self.text(105, y, 173, 29, center, 12, SUB, align="center")
        self.button(right, 283, y, 101, label, color=MINT)

    def gear(self, x, y):
        self.box(x-15, y-15, 30, 30, 15, "#00ffffff", key="menu")
        for i in range(8):
            dx, dy = math.cos(i*math.pi/4), math.sin(i*math.pi/4)
            self.line(x+6*dx, y+6*dy, x+8*dx, y+8*dy, SUB, 2.5)
        self.p.setBrush(Qt.BrushStyle.NoBrush)
        self.p.setPen(QPen(QColor(SUB), 1.6))
        for radius in (3, 6.5):
            self.p.drawEllipse(QPointF(x,y), radius, radius)

    def shell_rect(self):
        return self.rect().adjusted(1, 1, -1, -1)

    def paintEvent(self, event):
        self.p = QPainter(self)
        try:
            self.p.setRenderHint(QPainter.RenderHint.Antialiasing)
            self.p.setRenderHint(QPainter.RenderHint.TextAntialiasing)
            self.targets = {}
            self.w, self.h = self.panel_size()
            w, h = self.width(), self.height()
            colors = {"glass": ("#f33c566f", "#f21d2d44", "#f4403d58"),
                      "dark": ("#fa14171d", "#fa0c0e12", "#fa151921"),
                      "neon": ("#f51e3e52", "#fa111528", "#f5372559")}[self.settings["theme"]]
            bg = QLinearGradient(0, 0, w, h)
            for fraction, value in zip((0., .55, 1.), colors):
                bg.setColorAt(fraction, QColor(value))
            edge = QLinearGradient(0, 0, w, h)
            edge.setColorAt(0, QColor("#e8ffffff"))
            edge.setColorAt(.5, QColor("#30ffffff"))
            edge.setColorAt(1, QColor("#9ec4b0ff"))
            rect = QRectF(self.shell_rect())
            path = QPainterPath()
            path.addRoundedRect(rect, min(24, h/2), min(24, h/2))
            self.p.setPen(QPen(edge, 1.1))
            self.p.setBrush(bg)
            self.p.drawPath(path)
            self.p.setClipPath(path)
            if abs(w-self.w) + abs(h-self.h) > 3:
                self.p.setOpacity(max(0., 1 - (abs(w-self.w) + abs(h-self.h))/90))
                self.p.translate((w-self.w)/2, 0)
            getattr(self, "draw_" + self.page)()
            if self.warning and self.page != "mini":
                self.box(20, self.h-49, self.w-40, 34, 14, "#17283f")
                self.text(22, self.h-49, self.w-44, 34, self.warning, 12, WARN, align="center")
        finally:
            self.p.end()

    def page_marker(self):
        if self.files and self.settings["downloads"]:
            return ""
        page = self.settings.compact_page
        count = len(self.settings.merged_pages())
        return f"{page+1}/{count}" if count > 1 and page < count else ""

    def quota_text(self, title, width, size=13):
        """Elide a long model name first so the reading is always visible."""
        label, _, reading = title.rpartition(" ")
        font = QFont(self.font())
        font.setPixelSize(size)
        font.setWeight(QFont.Weight.DemiBold)
        metrics = QFontMetrics(font)
        available = width - metrics.horizontalAdvance(" " + reading) - 2
        return metrics.elidedText(label, Qt.TextElideMode.ElideRight, int(available)) + " " + reading

    def draw_mini(self):
        width = self.w - (42 if self.task else 0)
        self.targets["home"] = QRectF(0, 0, width, self.h)
        modes = self.settings.visible_modes()
        marker = self.page_marker()
        if marker:
            width -= 30
            self.text(width-6, 0, 26, self.h, marker, 11, SUB, False, "center")
        if self.files and self.settings["downloads"]:
            self.text(18, 0, width-36, self.h, "↓   " + self.files[0][1], 13, MINT, True, "center")
        elif all(k in state.PROVIDERS for k in modes):
            for i, source in enumerate(modes):
                start = 0 if i == 0 else 147
                end = width if len(modes) == 1 or i else 147
                if i:
                    self.line(start, 11, start, 27, "#52ffffff")
                value = self.quota_text(self.short_quota(source), end-start-27)
                font = QFont(self.font())
                font.setPixelSize(13)
                font.setWeight(QFont.Weight.DemiBold)
                length = min(end-start-27, QFontMetrics(font).horizontalAdvance(value)+5)
                left = start + (end-start-length-13)/2
                self.box(left, 15.5, 7, 7, 3.5, COLOR[source])
                self.text(left+13, 0, length, self.h, value, 13, WHITE, True)
        else:
            if len(modes) == 1:
                self.wave(15, 19, {"gpu": BLUE, "ram": LILAC}.get(modes[0], MINT))
                self.text(42, 0, width-52, self.h, self.mini_text(), 13, WHITE, True, "center")
            else:
                right = 0
                for i, (key, left, space) in enumerate(compact_layout(modes)[1]):
                    if i:
                        divider = (right + left) / 2
                        self.line(divider, 11, divider, 27, "#50ffffff")
                    right = left + space
                    if key == "music" and space >= 92:
                        self.wave(left, 19, MODE_COLOR[key])
                        left, space = left+28, space-28
                    value = self.mini_text(key, len(modes) > 2)
                    size = 13
                    if key in state.PROVIDERS:
                        size = 13 if len(modes) == 2 else 11 if len(modes) == 5 else 12
                        value = self.quota_text(value, space, size)
                    self.text(left, 0, space, self.h, value, size, MODE_COLOR[key], True, "center")
        if self.task:
            width = self.w - 42
            self.targets["task"] = QRectF(width,0,42,38)
            value = self.task["value"]
            self.text(width, 0, 37, 38, str(value)+"%" if value>=0 else "!", 11, MINT, True, "center")

    def player(self):
        self.box(20, 56, 364, 73, 18, CARD, RULE)
        self.box(32, 69, 47, 47, 12, "#25ffffff")
        self.wave(44, 92, MINT)
        if not self.track:
            self.text(92, 68, 220, 24, "暂无播放" if self.settings["music"] else "媒体已关闭", 16, WHITE, True)
            self.text(92, 93, 282, 22, "支持 MPRIS 的播放器开始播放后自动显示", 12, SUB)
            return
        self.text(92, 68, 155, 24, self.track["title"], 15, WHITE, True)
        self.text(92, 93, 155, 22, self.track.get("artist") or self.track["player"], 12, SUB)
        for i, command in enumerate(("previous", "play-pause", "next")):
            cx, cy = 267 + i*42, 92
            self.box(cx-18, cy-18, 36, 36, 18, "#33ffffff" if i==1 else "#00ffffff", key="media:"+command)
            if i == 1 and self.track.get("playing"):
                for x in (cx-5,cx+2):
                    self.box(x, cy-7, 3, 14, 1, WHITE)
            else:
                direction = -1 if i==0 else 1
                self.p.setPen(Qt.PenStyle.NoPen)
                self.p.setBrush(QColor(WHITE))
                self.p.drawPolygon(QPolygonF([QPointF(cx-4*direction,cy-6), QPointF(cx-4*direction,cy+6),
                                               QPointF(cx+5*direction,cy)]))
                if i != 1:
                    self.line(cx+6*direction, cy-6, cx+6*direction, cy+6, WHITE, 2)

    def hardware_rows(self):
        d = self.sensor_data
        card = self.current_gpu()
        ram_pct, ram_desc = mem_stats(d)
        return (("CPU", d.get("cpu_name") or "处理器", d.get("cpu_percent"), d.get("cpu_temp"), MINT),
                ("内存", ram_desc, ram_pct, None, LILAC),
                ("GPU", card.get("name") or "暂无显卡读数", card.get("percent"), card.get("temp"), BLUE))

    def draw_home(self):
        self.header("总览", time.strftime("%m/%d   %H:%M"))
        self.button("downloads", 221, 15, 57, "下载")
        self.button("tools", 282, 15, 38, "组件")
        self.gear(337, 29)
        self.player()
        enabled = self.settings.enabled()
        if enabled:
            width = 364 if len(enabled) == 1 else 178
            self.targets["quota"] = QRectF(20,137,364,77)
            for index, source in enumerate(enabled):
                left = 20 + index*186
                result = self.results[source]
                row = result.rows[0] if result.rows else None
                self.box(left,137,width,77,16, "#2bffffff" if self.hover=="quota" else CARD, RULE)
                self.text(left+13,144,width-25,21,row.label if row else state.PROVIDERS[source],13,COLOR[source],True)
                value = row.percent() if row else "…" if source in self.jobs else "—"
                self.text(left+13,162,width-24,32,value,24,WHITE,True)
                self.meter(left+13,201,width-26,row.remaining if row and value!="—" else 0,COLOR[source])
        else:
            self.box(20,137,364,77,16,CARD,RULE,"quota")
            self.text(34,145,180,23,"收起时显示",13,MINT,True)
            modes = self.settings.selected()
            label = " · ".join(state.MODES[key] for key in modes)
            self.text(34,167,262,34,label,15 if len(modes)>1 else 21,WHITE,True)
            self.text(303,159,65,30,"设置   ›",13,SUB,False,"right")
        self.box(20,222,364,117,17,CARD,RULE,"hardware")
        for i, (label, detail, load, temp, color) in enumerate(self.hardware_rows()):
            y = 225 + 37*i
            self.text(33,y,45,30,label,12,color,True)
            self.text(83,y,154 if temp is not None else 214,30,detail,12,WHITE)
            if temp is not None:
                self.text(238,y,68,30,degrees(temp),12,SUB,False,"right")
            self.text(307,y,64,30,percent(load),13,color,True,"right")
            self.meter(33,y+30,338,load,color,2.5)
        d = self.sensor_data
        volume = "已静音" if d.get("muted") else "音量 " + percent(d.get("volume"))
        power = ("已接电 " if d.get("plugged") else "电量 ") + percent(d["battery"]) if d.get("battery") is not None else ""
        self.button("quota:footer",20,350,60,"额度",color=MINT)
        self.text(86,350,222,29,"    ".join(filter(None, (volume,power))),12,SUB,align="center")
        self.button("task" if self.task else "hardware:footer",313,350,71,"任务" if self.task else "硬件")
        self.box(176,385,52,3,1.5,"#88ffffff")

    def draw_quota(self):
        enabled = self.settings.enabled()
        busy = any(k in self.jobs for k in enabled)
        failed = any(self.results[k].error for k in enabled)
        status = ("检测已关闭" if not enabled else "正在刷新…" if busy else
                  "刷新未完成" if failed else "每 5 分钟更新")
        self.header("剩余额度", status)
        if enabled:
            self.button("refresh",292,15,54,"刷新",color=SUB if busy else MINT)
        self.box(20,57,364,38,13,CARD,RULE)
        self.text(30,57,65,38,"自动检测",12,SUB)
        for i, key in enumerate(state.PROVIDERS):
            left, end = ((96,216),(227,380))[i]
            checked = self.settings[key]
            self.box(left,59,end-left,34,11,"#00ffffff",key="detect:"+key)
            self.text(left+8,57,end-left-48,38,state.PROVIDERS[key],13,WHITE if checked else SUB,True)
            self.box(end-41,67,32,18,9,COLOR[key] if checked else "#51ffffff")
            self.box(end-24 if checked else end-38,70,12,12,6,"#172c45" if checked else WHITE)
        self.line(220,68,220,84)
        if not enabled:
            self.text(22,109,153,24,"收起时显示",14,WHITE,True)
            self.text(178,109,205,24,"可多选 · 至少一项",12,SUB,False,"right")
            self.mode_buttons(141)
        else:
            self.offset = min(self.offset, self.max_offset())
            self.p.save()
            self.p.setClipRect(QRectF(18,99,368,self.h-154),Qt.ClipOperation.IntersectClip)
            y = 100 - self.offset
            for key in enabled:
                result = self.results[key]
                self.text(21,y,189,31,state.PROVIDERS[key],14,COLOR[key],True)
                stamp = "正在查询…" if key in self.jobs else ""
                if result.rows and not stamp:
                    stamp = time.strftime("%H:%M 更新",time.localtime(result.rows[0].observed))
                self.text(235,y,149,31,stamp,12,SUB,align="right")
                y += 31
                if not result.rows:
                    self.text(21,y,361,29,result.error or "正在查询…",12,SUB)
                    y += 29
                for row in result.rows:
                    value = row.percent()
                    self.text(21,y,135,29,row.label.removeprefix("Codex "),12)
                    self.meter(158,y+13,81,0 if value=="—" else row.remaining,COLOR[key],5)
                    self.text(240,y,49,29,value,13,WARN if row.remaining<=10 else WHITE,True,"right")
                    self.text(290,y,94,29,reset_text(row.reset) if value!="—" else "等待更新",12,SUB,align="right")
                    y += 29
            self.p.restore()
            if self.max_offset():
                self.box(390,99+199*self.offset/self.max_offset(),3,33,1.5,"#70ffffff")
        self.footer("tools","环境检测")
        if enabled:
            self.button("compact",133,self.h-46,119,"收起时显示",color=MINT)

    def mode_button(self, key, label, left, y, width):
        active = key in self.settings.selected()
        self.box(left,y,width,29,14,MODE_COLOR[key] if active else CARD,key="mode:"+key)
        if active:
            self.line(left+10,y+14,left+13,y+17,"#193249",1.7)
            self.line(left+13,y+17,left+19,y+11,"#193249",1.7)
        inset = 18 if active else 0
        self.text(left+inset,y,width-inset,29,label,12,"#193249" if active else SUB,active,"center")

    def mode_buttons(self, y):
        for index,(mode,label) in enumerate(state.MODES.items()):
            self.mode_button(mode,label,20+index*74,y,68)
        if len(self.settings.merged_pages()) > 1:
            hint = "收起后滚动鼠标滚轮，切换两页组合和各单项。"
        elif not self.settings.wheel_modes():
            hint = "收起后滚动鼠标滚轮，可打开其他页面。"
        elif len(self.settings.selected()) > 1:
            hint = "收起后滚动鼠标滚轮，在合并显示和各单项间切换。"
        else:
            hint = "收起后滚动鼠标滚轮，可切换显示内容。"
        self.text(22,y+34,361,23,hint,12,SUB)

    def draw_compact(self):
        self.header("收起时显示")
        self.text(133,18,190,25,"可多选 · 至少一项",12,SUB)
        self.text(22,54,360,23,"左侧选择是否显示，右侧选择额度项。隐藏不影响检测。",12,SUB)
        y = 85
        for provider in self.settings.enabled():
            self.mode_button(provider,state.PROVIDERS[provider],20,y,133)
            label = self.settings[provider + "_label"]
            if label and not any(r.label == label for r in self.results[provider].rows):
                label += " · 暂无数据"
            self.box(161,y,223,29,14,CARD,key="label:"+provider)
            self.text(175,y,183,29,label or "自动",12,COLOR[provider])
            self.line(361,y+13,365,y+17,SUB,1.4)
            self.line(365,y+17,369,y+13,SUB,1.4)
            y += 46
        self.line(20,y-5,384,y-5)
        self.mode_buttons(y+11)
        self.footer("quota","返回额度","自动保存")

    def draw_hardware(self):
        self.header("硬件监控","实时采样")
        cards = self.sensor_data.get("gpus", [])
        if len(cards)>1:
            self.button("switch",262,15,84,f"GPU {self.gpu+1}/{len(cards)}",color=BLUE)
        for i, (label,detail,load,temp,color) in enumerate(self.hardware_rows()):
            y = 56+i*89
            self.box(20,y,364,81,15,CARD,RULE)
            self.text(33,y+6,78,29,label,14,color,True)
            if i!=1:
                self.text(112,y+6,171,29,degrees(temp) if temp is not None else "无温度读数",13,SUB)
            self.text(287,y+4,84,31,percent(load),19,color,True,"right")
            if i==2 and self.current_gpu().get("total"):
                detail += "    " + memory(self.current_gpu().get("used"))+" / "+memory(self.current_gpu()["total"])
            self.text(33,y+32,338,27,detail,12)
            self.meter(33,y+64,338,load,color,5)
        self.footer("tools","组件管理","Linux 传感器")

    def draw_tools(self):
        self.header("组件管理","本机检测")
        self.button("refresh",279,15,63,"刷新",color=MINT)
        for i, key in enumerate(state.PROVIDERS):
            y = 56 + 108*i
            self.box(20,y,364,100,16,CARD,RULE)
            self.text(33,y+5,210,25,state.PROVIDERS[key]+" CLI",14,COLOR[key],True)
            active = self.settings[key]
            result = self.results[key]
            state_label = ("已关闭检测" if not active else "正在检测…" if key in self.jobs
                           else "已接入" if result.rows else "需要配置")
            self.text(235,y+5,136,25,state_label,12,COLOR[key] if result.rows else SUB,align="right")
            hint = (result.error or result.path or ("已获取账户额度" if result.rows else "正在查找本机工具…")) if active else "在剩余额度页打开检测后开始查询。"
            if key=="agy" and self.install_note and ("install" in self.jobs or not result.rows):
                hint = self.install_note
            self.text(33,y+29,339,25,hint,12,SUB)
            if key=="agy" and "install" in self.jobs:
                self.button("install",33,y+60,91,"取消下载")
            else:
                self.button("path:"+key,33,y+60,84,"指定程序")
                self.button("auto:"+key,124,y+60,86,"恢复自动")
                if key=="agy" and not result.rows:
                    self.button("install",221,y+60,141,"安装 AG CLI",color=MINT)
        self.box(20,273,364,75,16,CARD,RULE)
        self.text(33,278,306,25,"CPU 温度",14,MINT,True)
        self.text(33,301,338,20,"使用系统传感器，无需 Core Temp。",12,SUB)
        self.text(33,320,338,20,"未提供读数时，请检查内核驱动和读取权限。",12,SUB)
        self.footer("quota","剩余额度")

    def draw_downloads(self):
        self.header("下载活动","最近 5 分钟")
        if not self.files:
            self.text(28,123,348,34,"暂无下载" if self.settings["downloads"] else "已关闭下载监测",16,WHITE,True,"center")
            self.text(27,159,350,28,"监测系统下载目录中的临时文件",12,SUB,align="center")
        self.offset = min(self.offset, self.max_offset())
        self.p.save()
        self.p.setClipRect(QRectF(20,58,364,220), Qt.ClipOperation.IntersectClip)
        for i, (_, name, size) in enumerate(self.files):
            y = 58 + 44*i - self.offset
            self.box(20,y,364,38,12)
            self.text(33,y,239,38,name,13)
            self.text(270,y,101,38,f"{size/2**20:.1f} MiB",12,MINT,align="right")
        self.p.restore()
        self.footer("hardware","硬件监控")

    def draw_task(self):
        self.header("任务进度")
        value = self.task.get("value",0)
        self.text(22,62,352,28,self.task.get("title","暂无任务"),15,WHITE,True)
        self.meter(22,112,272,max(0,value),LILAC,6)
        self.text(300,100,81,29,"失败" if value<0 else f"{value}%",16,LILAC,True,"right")
        self.footer("quota","剩余额度")

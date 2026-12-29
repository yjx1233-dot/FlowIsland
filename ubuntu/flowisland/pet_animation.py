"""Animate companions around the capsule, in Qt logical pixels."""
from __future__ import annotations

from collections import deque
from dataclasses import dataclass
from pathlib import Path
from random import Random

from PyQt6.QtCore import QLineF, QRectF, Qt
from PyQt6.QtGui import QColor, QImage, QPainterPath, QPen

from .state import PETS, PET_LEVELS


# A positive face follows the upper rim, a negative face hangs below it.
TRAVEL = {
    1: "run roll reel creep spring skid tumble kick hops dash leap feint".split(),
    -1: "swing zip glide hangwalk run creep skate reel dart feint".split(),
}
REST = {
    1: "camera freeze juggle salute duck orbit windmill look".split(),
    -1: "nap bungee pendulum camera duck salute orbit".split(),
}
PAIRS = ("pass", "pull", "selfie", "vault")
STRIKES = ("jab", "fight-kick", "web", "sweep", "evade", "riposte")
REQUIRED = set((*TRAVEL[1], *TRAVEL[-1], *REST[1], *REST[-1], *PAIRS, *STRIKES,
                "guard", "exit", "wait"))
DENSITY = 1.5
SPEED = .67


def _atlas(pet_id):
    """Read the shared, tightly cropped frames. Never interpret a setting as a path."""
    path = Path(__file__).with_name("pets") / (pet_id if pet_id in PETS else "spider-duo")
    image = QImage(str(path.with_suffix(".png")))
    if image.isNull():
        raise ValueError("Missing or corrupt companion atlas")
    clips = {}
    with path.with_suffix(".txt").open(encoding="utf-8") as stream:
        for line in stream:
            name, milliseconds, count = line.split()
            duration = int(milliseconds) / 1000
            frames = []
            for _ in range(int(count)):
                x, y, w, h, dx, dy, progress, ax, ay, pin, strength = map(int, stream.readline().split())
                if (x < 0 or y < 0 or w <= 0 or h <= 0
                        or x + w > image.width() or y + h > image.height()):
                    raise ValueError("Invalid companion frame")
                frames.append((QRectF(x, y, w, h), QRectF(dx, dy, w, h), progress / 10000,
                               ax / DENSITY, ay / DENSITY, pin / 10000, strength / 1000))
            if not frames or duration <= 0 or name in clips:
                raise ValueError("Invalid companion clip")
            clips[name] = duration, frames
    if not REQUIRED.issubset(clips):
        raise ValueError("Incomplete companion atlas")
    # Let Qt expand only the source rectangle being drawn, not the full indexed atlas.
    return image, clips


@dataclass
class _Move:
    name: str
    start: float
    end: float
    face: int
    direction: int
    since: float
    duration: float
    arc: bool = False
    cross: bool = False

    def phase(self, now):
        return min(1., max(0., (now - self.since) / self.duration))

    def finish(self):
        if self.arc:
            self.direction *= -1
            if self.cross:
                self.face *= -1
        self.start = self.end
        self.arc = self.cross = False


class PetAnimation:
    """Two independent walkers, with a shared clock for encounters."""

    def __init__(self, pet_id):
        self.image, self.clips = _atlas(pet_id)
        self.random = Random()
        self.recent = deque(maxlen=4)
        self.combat = deque(maxlen=4)
        self.moves = []
        self.sequence = deque()
        self.pending = "duel"
        self.approaching = False
        self.next_meet = self.next_fight = 0.
        self.last_pair = None
        self.layout = None
        self.lane = 0
        self.solo = False
        self.size = self.speed = self.frequency = 1.
        self.now = 0.
        self.last_time = None

    def configure(self, solo, size, speed, frequency, eco):
        if self.solo != solo:
            self.solo = solo
            self.moves.clear()
            self.sequence.clear()
            self.pending = None if solo else "duel"
            self.approaching = False
        self.size, self.speed, rate = (
            max(PET_LEVELS[0], min(PET_LEVELS[-1], value)) / 100
            for value in (size, speed, frequency))
        if eco:
            rate *= .5
        if rate != self.frequency:
            # Only change the wait remaining before encounters, never an active pose.
            factor = self.frequency / rate
            self.next_fight = self.now + max(0., self.next_fight - self.now) * factor
            self.next_meet = self.now + max(0., self.next_meet - self.now) * factor
            self.frequency = rate

    def duel(self):
        if self.solo:
            return
        self.pending = "duel"
        # Finish the current gesture quickly before running towards the partner.
        for move in self.moves:
            remaining = move.since + move.duration - self.now
            if remaining > .36:
                move.duration *= .36 / remaining
                move.since = self.now + .36 - move.duration

    def _pick(self, options, history=None):
        if history is None:
            history = self.recent
        name = self.random.choice([k for k in options if k not in history] or options)
        history.append(name)
        return name

    def _duration(self, name):
        return self.clips[name][0] * self.random.uniform(.85, 1.15)

    def _sample(self, move):
        frames = self.clips[move.name][1]
        t = move.phase(self.now) * (len(frames) - 1)
        i = int(t)
        # The sprite is discrete, but its point of contact travels continuously.
        p = frames[i][2]
        if i + 1 < len(frames):
            p += (frames[i+1][2] - p) * (t - i)
        return frames[round(t)], move.start + (move.end - move.start) * min(1., max(0., p))

    def _spread(self, middle, face):
        half = 27 * self.unit
        self.moves = [_Move("wait", middle + d * half, middle + d * half,
                            face, d, self.now, 0.01) for d in (-1, 1)]

    def _start_pair(self, middle, face):
        self.approaching = False
        if self.pending == "duel":
            count = self.random.choice((3, 4))
            combo = [self._pick(STRIKES, self.combat) for _ in range(count)]
            self.sequence.extend(("guard", *combo, "exit"))
            self.next_fight = self.now + self.random.uniform(25, 40) * SPEED / self.frequency
        else:
            self.last_pair = self.pending
            self.sequence.append(self.last_pair)
        self.pending = None
        self._pair_step(middle, face)

    def _pair_step(self, middle, face):
        name = self.sequence.popleft()
        self.moves = [_Move(name, middle, middle, face, self.random.choice((-1, 1)),
                            self.now, self._duration(name))]

    def _meeting_points(self):
        a, b = self.moves
        half = 27 * self.unit
        pad = max(.25, half)
        middle = min(1 - pad, max(pad, (a.end + b.end) / 2))
        if b.end < a.end:
            half = -half
        return middle, [middle - half, middle + half]

    def _collect(self):
        """Gather at one rim. A pet on the opposite rim goes around the nearest free end."""
        a, b = self.moves
        half = 27 * self.unit
        if a.face != b.face:
            routes = [(abs(p.end - x), x, i) for i, p in enumerate(self.moves)
                      for x in self.edges]
            if not routes:
                # A capsule spanning the work area leaves no way around either side.
                self._start_pair(.5, a.face)
                return
            _, edge, i = min(routes)
            runner, partner = self.moves[i], self.moves[1-i]
            sign = 1 if edge else -1
            if runner.end == edge and abs(partner.end - edge) >= 2 * half - .0001:
                self.moves[i] = _Move("run", edge, edge, runner.face, sign, self.now, .63, True, True)
                self.moves[1-i] = _Move("wait", partner.end, partner.end, partner.face,
                                       sign, self.now, .63)
                return
            goals = [edge - sign * 2 * half] * 2
            goals[i] = edge
        else:
            middle, goals = self._meeting_points()
            if self.approaching or max(abs(a.end - goals[0]), abs(b.end - goals[1])) < self.unit:
                self._start_pair(middle, a.face)
                return
            self.approaching = True
        distance = max(abs(p.end - x) for p, x in zip(self.moves, goals))
        duration = min(1.3, .32 + distance / (215 * self.unit))
        self.moves = [_Move("run" if abs(x-p.end) > self.unit else "wait",
                            p.end, x, p.face, 1 if x > p.end else -1, self.now, duration)
                      for p, x in zip(self.moves, goals)]

    def _wander(self, i):
        p = self.moves[i]
        other = None if self.solo else self.moves[1-i]
        x, face, sign = p.end, p.face, p.direction
        gap = 52 * self.unit
        if other:
            lo, hi = sorted((other.start, other.end))
        if (x in self.edges and x == (1 if sign > 0 else 0)
                and (not other or hi <= x-gap or lo >= x+gap)):
            name = self._pick(("creep", "run"))
            return _Move(name, x, x, face, sign, self.now, self.random.uniform(1, 1.65),
                         True, not self.lane)
        # Reserve the entire other move until it finishes; a turn occupies both lanes.
        left, right = 0., 1.
        if other and (other.face == face or other.arc):
            if x < lo:
                right = lo - gap
            else:
                left = hi + gap
        if self.frequency < 1 and p.name != "wait" and self.random.random() > self.frequency:
            return _Move("wait", x, x, face, sign, self.now, self.random.uniform(.65, 1.22) / self.frequency)
        if self.random.random() < .21 and x not in (0, 1):
            sign *= -1
        if (right-x if sign > 0 else x-left) < 12 * self.unit:
            sign *= -1
        room = right - x if sign > 0 else x - left
        if room <= self.unit or (p.name not in REST[face] and self.random.random() < .26 * self.frequency):
            name = self._pick(REST[face])
            return _Move(name, x, x, face, sign, self.now, self._duration(name))
        name = self._pick(TRAVEL[face])
        distance = self.random.uniform(60, 174) * self.unit
        goal = (right if sign > 0 else left) if room - distance < 34 * self.unit else x + sign * distance
        duration = self._duration(name) * min(1.36, max(.78, abs(goal-x) / (100 * self.unit)))
        return _Move(name, x, goal, face, sign, self.now, duration)

    def _reflow(self):
        """Keep the playhead and bend angle while the capsule changes length."""
        for m in self.moves:
            if (m.arc and (m.end not in self.edges or (m.cross and self.lane))
                    or self.lane and self.lane != m.face):
                # The old route is no longer safe. Resume from the closest point.
                m.start = m.end = self._sample(m)[1]
                m.face = self.lane or m.face
                m.arc = m.cross = False
                m.since = self.now - m.duration - 1
        if self.solo:
            return
        a, b = self.moves
        if self.approaching:
            # Retarget in flight, preserving the original arrival time even if
            # the width changes every frame of an animated size transition.
            _, (a.end, b.end) = self._meeting_points()
        if a.face != b.face and not (a.arc or b.arc):
            return
        # Constrain only the overlapping part of the two booked paths. This also
        # leaves the two ends of a very short clock-only island available for turns.
        a, b = sorted(self.moves, key=lambda m: self._sample(m)[1])
        far, near = max(a.start, a.end), min(b.start, b.end)
        half = 26 * self.unit
        if near - far < 2 * half:
            mid = min(1-half, max(half, (near+far)/2))
            a.start, a.end = min(a.start, mid-half), min(a.end, mid-half)
            b.start, b.end = max(b.start, mid+half), max(b.end, mid+half)

    def _advance(self, layout):
        if self.solo:
            if not self.moves:
                direction = self.random.choice((-1, 1))
                self.moves = [_Move("wait", .5, .5, self.lane or 1, direction, self.now, .01)]
            if layout != self.layout:
                self._reflow()
            move = self.moves[0]
            if move.phase(self.now) >= 1:
                move.finish()
                self.moves[0] = self._wander(0)
            return
        if not self.moves:
            self._start_pair(.5, self.lane or 1)
        if len(self.moves) == 1:
            shared = self.moves[0]
            shared.face = self.lane or shared.face
            half = 27 * self.unit
            mid = min(1-half, max(half, shared.end))
            shared.start = shared.end = mid
            if self.pending == "duel":
                self.sequence.clear()
                self._start_pair(mid, shared.face)
            elif shared.phase(self.now) == 1:
                if self.sequence:
                    self._pair_step(mid, shared.face)
                else:
                    self.next_meet = self.now + self.random.uniform(9, 16) * SPEED / self.frequency
                    self._spread(mid, shared.face)
            return

        if layout != self.layout:
            self._reflow()
        if self.now >= self.next_fight:
            self.pending = "duel"
        elif (not self.pending and self.now >= self.next_meet
              and self.moves[0].face == self.moves[1].face):
            self.pending = self.random.choice([name for name in PAIRS if name != self.last_pair])
        ready = [m.phase(self.now) >= 1 for m in self.moves]
        for done, m in zip(ready, self.moves):
            if done:
                m.finish()
        if self.pending:
            if all(ready):
                self._collect()
        else:
            for i, done in enumerate(ready):
                if done:
                    self.moves[i] = self._wander(i)

    def _paint(self, painter, move, radius, span, scale):
        (source, target, _, ax, ay, pin, strength), x = self._sample(move)
        sign, face = move.direction, move.face
        painter.save()
        painter.translate(radius + x * span, radius)
        if move.arc:
            phase = move.phase(self.now)
            amount = phase if move.cross else min(phase, 1 - phase) * 2
            sweep = 180 if move.cross else 90
            painter.rotate(sign * face * sweep * amount**2 * (3 - 2 * amount))
            if not move.cross and phase > .5:
                sign *= -1
        painter.translate(0, -face * radius)
        painter.scale(sign * scale, face * scale)
        if pin >= 0 and strength > 0:
            end = (move.start + (move.end - move.start) * pin - x) * sign / self.unit
            silk = QLineF(ax, ay, ax + (end - ax) * strength, ay * (1 - strength))
            for color, width in (("#9e2c466a", 2.1), ("#f6fbff", 1.)):
                painter.setPen(QPen(QColor(color), width))
                painter.drawLine(silk)
        painter.scale(1 / DENSITY, 1 / DENSITY)
        painter.drawImage(target, self.image, source)
        painter.restore()

    def draw(self, painter, seconds, width, height, above, below, left, right):
        span = width - height
        scale = min(self.size, span / (55 if self.solo else 110), max(above, below) / 84)
        if scale <= 0 or height <= 0:
            return
        # Reserve the reach of the longest hanging pose at the screen's sides.
        margin = min(38 * scale - height / 2, (span - (12 if self.solo else 54) * scale) / 2)
        inset = max(0., margin - left)
        span -= inset + max(0., margin - right)
        # Integrate deltas so changing speed never jumps to a different frame.
        if self.last_time is not None:
            self.now += max(0., seconds - self.last_time) * SPEED * self.speed
        self.last_time = seconds
        self.unit = scale / span
        if above + 1e-6 < 84 * scale:
            self.lane = -1
        elif below + 1e-6 < 84 * scale:
            self.lane = 1
        elif min(above, below) >= 88 * scale:
            self.lane = 0
        self.edges = tuple(i for i, room in enumerate((left, right)) if room >= 42 * scale)
        layout = self.lane, self.edges, self.unit
        self._advance(layout)
        self.layout = layout
        painter.save()
        try:
            clip = QPainterPath()
            clip.addRect(QRectF(-left, -above, left+width+right, above+height+below))
            clip.addRoundedRect(QRectF(2, 2, width-4, height-4), height/2-2, height/2-2)
            painter.setClipPath(clip, Qt.ClipOperation.IntersectClip)
            painter.translate(inset, 0.)
            for move in self.moves:
                self._paint(painter, move, height/2, span, scale)
        finally:
            painter.restore()

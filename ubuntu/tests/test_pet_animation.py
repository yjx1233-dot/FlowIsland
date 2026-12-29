"""Draw real companion frames to memory. No window, accounts or preferences needed."""
from importlib.util import find_spec
import unittest


HAS_QT = find_spec("PyQt6") is not None
if HAS_QT:
    from PyQt6.QtGui import QImage, QPainter
    from flowisland.pet_animation import PAIRS, SPEED, STRIKES, PetAnimation


@unittest.skipUnless(HAS_QT, "PyQt6 is not installed")
class PetAnimationTests(unittest.TestCase):
    def setUp(self):
        self.pets = PetAnimation("spider-duo")
        self.pets.random.seed(722)
        self.image = QImage(610, 278, QImage.Format.Format_ARGB32_Premultiplied)

    def draw(self, seconds, width=322, above=200, below=200, left=80, right=80):
        self.image.fill(0)
        painter = QPainter(self.image)
        try:
            painter.translate(80, 120)
            transform = painter.transform()
            self.pets.draw(painter, seconds, width, 38, above, below, left, right)
            self.assertEqual(painter.transform(), transform)
        finally:
            painter.end()
        return self.pets.moves

    def visible(self, top, height):
        region = self.image.copy(0, 120 + top, self.image.width(), height)
        empty = QImage(region.size(), region.format())
        empty.fill(0)
        return region != empty

    def test_first_frame_and_docking_in_the_middle_of_a_duel(self):
        self.pets.duel()
        shared, = self.draw(0, above=0)
        self.assertEqual(shared.name, "guard")
        self.assertFalse(self.visible(-120, 120))
        self.assertFalse(self.visible(3, 32))
        self.assertTrue(self.visible(38, 120))
        switched, = self.draw(.2, below=0)
        self.assertIs(shared, switched)
        self.assertTrue(self.visible(-120, 120))
        self.assertFalse(self.visible(38, 120))
        self.assertFalse(self.visible(3, 32))
        self.draw(.3, width=38)
        self.assertFalse(self.visible(-120, 278))

    def test_manual_duel_from_opposite_edges(self):
        for step in range(1200):
            moves = self.draw(step / 10)
            if len(moves) == 2 and moves[0].face != moves[1].face:
                break
        else:
            self.fail("No complete corner crossing in two simulated minutes")
        self.pets.duel()
        names = []
        for tick in range(1, 126):
            moves = self.draw((step + tick) / 10)
            if len(moves) == 1 and (not names or names[-1] != moves[0].name):
                names.append(moves[0].name)
                if names[-1] == "exit":
                    break
        self.assertEqual(names[:1], ["guard"])
        self.assertEqual(names[-1:], ["exit"])
        hits = names[1:-1]
        self.assertIn(len(hits), (3, 4))
        self.assertTrue(set(hits) <= set(STRIKES))
        self.assertEqual(len(hits), len(set(hits)))

    def test_changing_length_keeps_playhead_and_spacing(self):
        checked = set()
        for step in range(900):
            t = step / 10
            moves = self.draw(t, width=450, above=0)
            if len(moves) == 1:
                mode = "pair"
            elif any(m.arc for m in moves):
                mode = "turn"
            elif any(m.start != m.end for m in moves):
                mode = "travel"
            else:
                continue
            if mode in checked:
                continue
            before = [(m.name, m.since, m.arc) for m in moves]
            for width in (350, 322, 238, 166, 112, 166, 450):
                poses = self.draw(t, width=width, above=0)
                self.assertEqual(before, [(m.name, m.since, m.arc) for m in poses])
                self.assertTrue(self.visible(10, 148))
                if len(poses) == 2:
                    x, y = [self.pets._sample(m)[1] for m in poses]
                    self.assertGreaterEqual(abs(x-y), 51.99 * self.pets.unit)
                self.assertTrue(all(not m.cross and m.face == -1 for m in poses))
            checked.add(mode)
            if len(checked) == 3:
                break
        self.assertEqual(checked, {"pair", "turn", "travel"})

    def test_collect_during_continuous_resizing(self):
        for step in range(150):
            if len(self.draw(step / 10)) == 2:
                break
        self.pets.duel()
        for i in range(60):
            poses = self.draw((step + i) / 10, width=(450, 238, 166, 112)[i % 4])
            if len(poses) == 1 and poses[0].name == "guard":
                break
        else:
            self.fail("Repositioning the meeting must not reset the arrival time")

    def test_solo_uses_one_walker_and_disables_duels(self):
        self.draw(0)
        self.pets.configure(True, 140, 120, 60, True)
        crossings, pauses = 0, 0
        for step in range(1, 600):
            if step % 20 == 0:
                self.pets.duel()
            move, = self.draw(step / 10, width=112)
            self.assertNotIn(move.name, (*PAIRS, *STRIKES, "guard", "exit"))
            self.assertAlmostEqual(self.pets.unit, 1 / 55)
            crossings += int(move.cross)
            pauses += int(move.name == "wait")
        self.assertGreater(crossings, 0)
        self.assertGreater(pauses, 5)
        self.pets.configure(False, 140, 120, 60, True)
        pair, = self.draw(60, width=112)
        self.assertEqual(pair.name, "guard")
        self.assertAlmostEqual(self.pets.unit, 1 / 110)

    def test_speed_and_frequency_are_independent(self):
        self.draw(500)
        at_start = self.pets.next_fight
        self.draw(500.1)
        elapsed = self.pets.now
        self.pets.configure(False, 140, 60, 140, True)
        self.draw(500.1)
        self.assertAlmostEqual(self.pets.now, elapsed)
        self.assertAlmostEqual(self.pets.unit, 1.4 / (322 - 38))
        self.assertAlmostEqual(self.pets.next_fight - elapsed, (at_start - elapsed) / .7)
        self.draw(500.2)
        self.assertAlmostEqual(self.pets.now - elapsed, .1 * .6 * SPEED)
        self.pets.configure(False, 60, 140, 140, False)
        self.draw(500.3)
        self.assertAlmostEqual(self.pets.now - elapsed, .2 * SPEED)
        self.assertAlmostEqual(self.pets.unit, .6 / (322 - 38))

    def test_long_run_uses_open_sides_and_varied_moves(self):
        names = set()
        arcs = set()
        for step in range(1200):
            above, below, left, right = (0, 500, 56, 0) if step < 600 else (500, 0, 0, 56)
            for m in self.draw(step / 8, 166, above, below, left, right):
                self.assertEqual(m.face, -1 if not above else 1)
                self.assertFalse(m.cross)
                if m.arc:
                    self.assertEqual(m.end, 0 if left else 1)
                    arcs.add(m.end)
                names.add(m.name)
        self.assertEqual(arcs, {0, 1})
        self.assertGreater(len(names), 12)

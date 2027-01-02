"""The glass of the Gleam OS island, as far as it can be tested without a desktop: python3 tests/test_glass.py"""
import pathlib
import sys
import unittest

sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent.parent / "standalone"))
import glass

SIZES = {0: 2, 1: 2, 2: 6, 3: 0}        # numbers after each step of an outline


class Glass(unittest.TestCase):
    def test_outline(self):
        for box in ((0, 0, 1, 1, 0), (10, 4, 200, 36, 18), (10.5, 4, 255, 168, 28)):
            path, at, points = glass.pill(*box), 0, []
            self.assertTrue(all(isinstance(n, int) for n in path))
            while at < len(path):
                step = SIZES[path[at]]
                points += path[at + 1:at + 1 + step]
                at += 1 + step
            self.assertEqual(at, len(path))
            x, y, w, h, _ = box
            self.assertEqual((min(points[::2]), max(points[::2])), (round(x * 256), round((x + w) * 256)))
            self.assertEqual((min(points[1::2]), max(points[1::2])), (round(y * 256), round((y + h) * 256)))

    def test_material(self):
        for dark in (True, False):
            for side in (2, 30, 168):
                (blur, bevel, depth, ior, profile, _bend, chroma), tint, _, _ = glass.material(dark, side)
                self.assertGreaterEqual(ior, 1)         # the desktop ends programs that send less
                self.assertTrue(all(n >= 0 for n in (blur, bevel, depth, profile, chroma)))
                self.assertLessEqual(bevel, max(1, side / 2))
                self.assertTrue(all(0 <= n <= 1 for n in tint))
        self.assertEqual(glass.material(True, 40, 0)[1][3], 0)      # fades out


if __name__ == "__main__":
    unittest.main()

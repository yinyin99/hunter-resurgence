"""Tests of shrink.py: python -m unittest discover -s tools/images (needs Pillow)."""
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import shrink
from PIL import Image


class Sizes(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.exact, cls.prefix = shrink.slot_sizes()

    def size(self, key):
        return shrink.target(key, self.exact, self.prefix)

    def test_a_help_video_picture_is_drawn_in_the_900_pixel_window_so_its_target_is_not_below_that(self):
        w, h = self.size("video-12")
        self.assertGreaterEqual((w, h), (900, 506))

    def test_a_picture_with_the_biggest_place_among_its_places_wins(self):
        # drawn small in a list (185 x 138 in the manifest, the help page) and 900 x 506 in the window: the window decides
        self.assertGreaterEqual(self.size("video-3")[0], 900)
        self.assertGreaterEqual(self.size("photo-3")[0], 900)

    def test_the_maps_and_the_page_background_keep_their_size(self):
        for key in ("map-01", "marker-lodge", "reserve-03", "page-bg"):
            self.assertIsNone(self.size(key))

    def test_a_small_slot_gets_twice_its_size(self):
        self.assertEqual(self.size("trophy-x"), (147, 147))

    def test_a_name_nobody_draws_has_no_size(self):
        self.assertIsNone(self.size("never-drawn-key"))


class Convert(unittest.TestCase):
    def make(self, size):
        f = Path(tempfile.mkdtemp()) / "p.png"
        Image.new("RGB", size, (200, 30, 30)).save(f)
        return f

    def test_a_480_by_360_picture_drawn_at_900_is_not_made_smaller(self):
        _, before, after = shrink.convert(self.make((480, 360)), (900, 506), 2, 85)
        self.assertEqual(before, after)

    def test_a_big_picture_in_a_small_slot_is_cut_to_twice_the_slot_and_keeps_its_ratio(self):
        _, before, after = shrink.convert(self.make((800, 400)), (100, 100), 2, 85)
        self.assertEqual(after, (200, 100))

    def test_an_unknown_size_keeps_the_pixels(self):
        _, before, after = shrink.convert(self.make((800, 400)), None, 2, 85)
        self.assertEqual(before, after)


if __name__ == "__main__":
    unittest.main()

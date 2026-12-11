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

    def test_an_avatar_is_not_made_smaller_than_the_place_it_is_drawn_biggest_in(self):
        # the profile draws it at 171 px, the boards at 160, the settings at 150: all by a variable name (`@avatar`), never a literal
        for key in ("avatar-1000001", "avatar-default"):
            w, h = self.size(key)
            self.assertGreaterEqual((w, h), (171, 171))
        _, before, after = shrink.convert(Convert.make(Convert, (256, 256)), self.size("avatar-12"), 2, 85)
        self.assertEqual(before, after)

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

    def test_the_colour_profile_is_kept(self):
        from PIL import ImageCms
        icc = ImageCms.ImageCmsProfile(ImageCms.createProfile("sRGB")).tobytes()
        f = Path(tempfile.mkdtemp()) / "p.png"
        Image.new("RGB", (300, 300), (10, 120, 200)).save(f, icc_profile=icc)
        data, _, _ = shrink.convert(f, None, 2, 85)
        import io
        self.assertEqual(Image.open(io.BytesIO(data)).info.get("icc_profile"), icc)

    def keyed(self, mode, size=(4, 4)):
        f = Path(tempfile.mkdtemp()) / "p.png"
        im = Image.new("RGB", size, (0, 0, 0))
        im.paste((200, 30, 30), (size[0] // 2, 0, size[0], size[1]))
        if mode == "P":
            im = im.convert("P")
            im.save(f, transparency=im.getpixel((0, 0)))
        else:
            im.save(f, transparency=(0, 0, 0))
        return f

    def test_a_colour_key_becomes_alpha_and_a_picture_without_one_stays_rgb(self):
        import io
        for mode in ("RGB", "P"):
            for size, target in (((4, 4), None), ((400, 400), (100, 100))):  # the second is resized: the keyed colour must survive it
                data, _, _ = shrink.convert(self.keyed(mode, size), target, 1, 85)
                out = Image.open(io.BytesIO(data))
                self.assertEqual(out.mode, "RGBA")
                self.assertEqual(out.getpixel((0, 0))[3], 0)
                self.assertEqual(out.getpixel((out.width - 1, 0))[3], 255)
                if target:  # the resize blends the keyed side with the opaque one: a partial alpha at the boundary, which a resize before the conversion cannot give
                    self.assertTrue(any(0 < out.getpixel((x, 0))[3] < 255 for x in range(out.width // 2 - 3, out.width // 2 + 3)))
        data, _, _ = shrink.convert(self.make((4, 4)), None, 2, 85)
        self.assertEqual(Image.open(io.BytesIO(data)).mode, "RGB")

    def test_an_unknown_size_keeps_the_pixels(self):
        _, before, after = shrink.convert(self.make((800, 400)), None, 2, 85)
        self.assertEqual(before, after)


class Run(unittest.TestCase):
    def run_tool(self, src, out):
        argv, sys.argv = sys.argv, ["shrink.py", str(src), str(out)]
        try:
            shrink.main()
        finally:
            sys.argv = argv
        rows = {r.split("\t")[0]: r.split("\t") for r in (out / "report.tsv").read_text().splitlines()[1:]}
        return rows, (out / "replace.txt").read_text().split()

    def folder(self, *names):
        src = Path(tempfile.mkdtemp())
        grad = Image.linear_gradient("L").resize((400, 400)).convert("RGB")
        for name in names:
            grad.save(src / name)
        return src, Path(tempfile.mkdtemp())

    def test_two_files_of_one_key_end_with_the_webp_served(self):
        src, out = self.folder("a.jpg", "a.png")
        rows, replaced = self.run_tool(src, out)
        self.assertEqual(rows["a.jpg"][5], "written")
        self.assertTrue(rows["a.png"][5].startswith("replaced"))
        # both originals are to be deleted, else a.png (before a.webp in name order) would still be served
        self.assertEqual(sorted(replaced), ["a.jpg", "a.png"])
        self.assertEqual([p.name for p in out.glob("*.webp")], ["a.webp"])

    def test_the_later_file_stays_when_the_served_one_is_not_replaced(self):
        src, out = self.folder("a.jpg")
        frame = Image.new("RGB", (8, 8), (1, 2, 3))
        frame.save(src / "A.png", save_all=True, append_images=[Image.new("RGB", (8, 8), (9, 9, 9))])  # an animation is not converted; "A" sorts before "a", so it is the one served
        rows, replaced = self.run_tool(src, out)
        self.assertTrue(rows["A.png"][5].startswith("kept"))
        self.assertTrue(rows["a.jpg"][5].startswith("kept"))
        self.assertEqual(replaced, [])

    def test_a_key_with_a_webp_is_left_alone(self):
        src, out = self.folder("b.png")
        Image.linear_gradient("L").resize((400, 400)).convert("RGB").save(src / "b.webp")
        rows, replaced = self.run_tool(src, out)
        self.assertTrue(rows["b.png"][5].startswith("kept"))
        self.assertEqual(replaced, [])

    def test_the_output_folder_is_not_the_pictures_folder_or_inside_it(self):
        src, _ = self.folder("a.png")
        for out in (src, src / "out", src / "out" / "deeper"):
            argv, sys.argv = sys.argv, ["shrink.py", str(src), str(out)]
            try:
                with self.assertRaises(SystemExit) as stop:
                    shrink.main()
            finally:
                sys.argv = argv
            self.assertEqual(stop.exception.code, 2)
            self.assertFalse((src / "out").exists())


if __name__ == "__main__":
    unittest.main()

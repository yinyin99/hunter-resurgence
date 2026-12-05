"""Shrink the landing page's background video (docs/images.md#smaller-pictures, #1290).

    python tools/images/shrink-video.py <bg-hero.webm> <out.webm> [--crf 38] [--width 1000]

Writes a VP9 copy without sound, scaled to `width` (the page draws it 980 px wide, at most 1220) with ffmpeg (on the PATH). The source is
never changed. A higher `--crf` is smaller and softer: 36 keeps 2.65 MB of a 7.1 MB source, 42 keeps 1.5 MB.
"""
import argparse
import subprocess
import sys

ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
ap.add_argument("src")
ap.add_argument("out")
ap.add_argument("--crf", type=int, default=38)
ap.add_argument("--width", type=int, default=1000)
a = ap.parse_args()
sys.exit(subprocess.call(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", a.src, "-an", "-vf", f"scale={a.width}:-2",
                          "-c:v", "libvpx-vp9", "-b:v", "0", "-crf", str(a.crf), "-row-mt", "1", "-deadline", "good", "-cpu-used", "2", "-g", "150", a.out]))

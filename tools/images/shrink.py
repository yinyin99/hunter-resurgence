"""Shrink the operator's picture folder (docs/images.md#smaller-pictures, #1290).

    python tools/images/shrink.py <pictures-dir> <out-dir> [--quality 85] [--scale 2]

Reads <pictures-dir> and never changes it. For each .png/.jpg/.jpeg it works out the largest size the pages draw that slot at (every
`<AssetSlot Name=... Width=... Height=...>` of src/Ui/**/*.razor, a name built from data counting as a prefix), keeps `scale` times that
size at most (2: for screens of double density), and writes <out-dir>/<key>.webp when that saves at least 10 %. A picture with no known
place, the maps and the markers (they zoom) are only re-encoded, never made smaller. `report.tsv` lists every file; `replace.txt` lists
the originals the new files replace: the website takes the first file of a slot in name order, so a `.png` would still win over its
`.webp` until it is deleted. Needs Pillow.
"""
import argparse
import io
import os
import re
import sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
KEEP_SIZE = ("map-", "marker-", "reserve-")  # drawn zoomed and panned: the file is the detail
FIXED = {"page-bg": None}  # a CSS background, drawn as wide as the window: re-encoded only
MIN_SAVING = 0.10


def key_of(name):
    """AssetImages.Key: lower case, every run outside a-z0-9 one '-', none at either end."""
    return re.sub(r"-+", "-", re.sub(r"[^a-z0-9]", "-", name.lower())).strip("-")


def bump(table, key, size):
    old = table.get(key, (0, 0))
    table[key] = (max(old[0], size[0]), max(old[1], size[1]))


def slot_sizes():
    """(exact key -> (w, h), prefix -> (w, h)): the largest size any page draws each name at.

    Three places count (a name with "avatar" in its expression is the avatar family): every `<AssetSlot Name=... Width=... Height=...>` of src/Ui (a name built from data is a prefix), the sizes of
    the manifest (src/Ui/AssetSlots.cs), and a slot drawn under a name that is a variable (the video window: 900 x 506) for every name
    that is handed to it (`["Slot"] = $"video-{id}"`). The largest wins, so a picture drawn big in one place is never made smaller."""
    exact, prefix, variable = {}, {}, (0, 0)
    ui = ROOT / "src" / "Ui"
    tag = re.compile(r"<AssetSlot\s+Name=\"(?P<name>.*?)\"\s+(?P<rest>(?:Width|Height|Class)=.*?)/>", re.S)
    for razor in ui.rglob("*.razor"):
        for m in tag.finditer(razor.read_text(encoding="utf-8")):
            w, h = re.search(r'Width="(\d+)"', m["rest"]), re.search(r'Height="(\d+)"', m["rest"])
            if not (w and h):
                continue
            size, name = (int(w[1]), int(h[1])), m["name"]
            if "@" not in name and "{" not in name:
                bump(exact, key_of(name), size)
                continue
            lit = re.search(r"\"([A-Za-z0-9][^\"{}]*)", name) or re.match(r"@\(?\$\"([^{\"]*)", name)
            if lit:
                bump(prefix, key_of(lit[1]) + "-", size)
            elif re.search("avatar", name, re.I):  # `@f.Avatar`, `@avatar`, `@r.Avatar`: the names of Avatars.Slot, avatar-<id> and avatar-default
                bump(prefix, "avatar-", size)
                bump(exact, "avatar-default", size)
            else:
                variable = (max(variable[0], size[0]), max(variable[1], size[1]))
    manifest = (ui / "AssetSlots.cs").read_text(encoding="utf-8")
    for m in re.finditer(r'(?:\bL\(|\bnew\()"(?P<key>[^"]+)",\s*"[^"]*",\s*"(?P<w>\d+)x(?P<h>\d+)"', manifest):
        bump(prefix if m["key"].endswith("-") else exact, key_of(m["key"]) + ("-" if m["key"].endswith("-") else ""), (int(m["w"]), int(m["h"])))
    if variable != (0, 0):
        for path in list(ui.rglob("*.razor")) + list(ui.rglob("*.cs")):
            for m in re.finditer(r'\["Slots?"\]\s*=\s*[^;\n]*?\$?"([A-Za-z0-9][A-Za-z0-9-]*)(\{|")', path.read_text(encoding="utf-8")):
                bump(prefix if m[2] == "{" or m[1].endswith("-") else exact, key_of(m[1]) + ("-" if m[2] == "{" or m[1].endswith("-") else ""), variable)
        bump(exact, "video", variable)
    return exact, prefix


def target(key, exact, prefix):
    """The largest size to draw `key` at, or None when it is not known (or must keep its size)."""
    if key.startswith(KEEP_SIZE) or key in FIXED:
        return None
    sizes = [exact[key]] if key in exact else []
    sizes += [s for p, s in prefix.items() if key.startswith(p)]
    return (max(s[0] for s in sizes), max(s[1] for s in sizes)) if sizes else None


def convert(path, size, scale, quality):
    im = Image.open(path)
    im.load()
    if getattr(im, "is_animated", False):
        return None
    w, h = im.size
    icc = im.info.get("icc_profile")
    if im.mode == "CMYK":  # the profile describes the inks, not the RGB the conversion makes
        im, icc = im.convert("RGB"), None
    if "transparency" in im.info:  # a colour key (tRNS) is dropped by WEBP: make it alpha before the resize, which would blur the keyed colour
        im = im.convert("RGBA")
    if size:
        limit = min(1.0, scale * size[0] / w, scale * size[1] / h)
        if limit < 1:
            im = im.resize((max(1, round(w * limit)), max(1, round(h * limit))), Image.LANCZOS)
    if im.mode not in ("RGB", "RGBA"):
        im = im.convert("RGBA" if im.mode in ("LA", "PA", "P") else "RGB")
    out = io.BytesIO()
    im.save(out, "WEBP", quality=quality, method=4, icc_profile=icc)  # the colour profile travels with the picture, so the colours do not shift
    return out.getvalue(), (w, h), im.size


def one(job):
    f, out, size, scale, quality, skip = job
    orig = f.stat().st_size
    if skip:
        return (f.name, orig, orig, "", "", skip)
    done = convert(f, size, scale, quality)
    if done and len(done[0]) <= orig * (1 - MIN_SAVING):
        (out / (key_of(f.stem) + ".webp")).write_bytes(done[0])
        return (f.name, orig, len(done[0]), "%dx%d" % done[1], "%dx%d" % done[2], "written")
    return (f.name, orig, orig, "", "", "kept")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("src")
    ap.add_argument("out")
    ap.add_argument("--quality", type=int, default=85)
    ap.add_argument("--scale", type=float, default=2.0)
    a = ap.parse_args()
    src, out = Path(a.src).resolve(), Path(a.out).resolve()
    if out == src or src in out.parents:
        ap.error("the output folder must be another folder than the pictures' folder, and not inside it")
    out.mkdir(parents=True, exist_ok=True)
    exact, prefix = slot_sizes()
    # the website serves the first file of a key in name order: only that one is converted. When it is replaced, every other file of the
    # key goes too (a.jpg and a.png: the left over a.png would sort before a.webp and be served); a key that already has a .webp stays
    groups = {}
    for f in sorted(src.iterdir(), key=lambda f: f.name):
        if f.suffix.lower() in (".png", ".jpg", ".jpeg") and not f.name.startswith("."):
            groups.setdefault(key_of(f.stem), []).append(f)
    has_webp = {key_of(f.stem) for f in src.iterdir() if f.suffix.lower() == ".webp"}
    jobs = [(g[0], out, target(key, exact, prefix), a.scale, a.quality, "kept: the key has a .webp already" if key in has_webp else "") for key, g in groups.items()]
    with ProcessPoolExecutor(max_workers=max(1, (os.cpu_count() or 2) // 2)) as pool:
        first = list(pool.map(one, jobs, chunksize=8))
    rows, replaced, before, after = [], [], 0, 0
    for row, group in zip(first, groups.values()):
        rows.append(row)
        for f in group[1:]:
            rows.append((f.name, f.stat().st_size, f.stat().st_size, "", "", "replaced with the same key's .webp" if row[5] == "written" else "kept: an earlier file of the key is served"))
        if row[5] == "written":
            replaced += [f.name for f in group]
            before, after = before + sum(f.stat().st_size for f in group), after + row[2]
    (out / "report.tsv").write_text("file\tbefore\tafter\tsize before\tsize after\tresult\n" + "\n".join("\t".join(map(str, r)) for r in rows) + "\n")
    (out / "replace.txt").write_text("\n".join(replaced) + "\n")
    print(f"{len(replaced)} of {len(rows)} pictures replaced: {before} -> {after} bytes")


if __name__ == "__main__":
    sys.exit(main())

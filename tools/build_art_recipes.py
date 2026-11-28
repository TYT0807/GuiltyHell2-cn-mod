"""Regenerate data/art/ from the working translation tree (developer machine only).

The MOD repaints text that is baked into bitmaps (signposts, the battle number
atlas, the help book pages). The repainted PNGs are derived from the game's own
art, so they may not be published; what ships instead is the recipe - coordinates,
replacement strings and the font - and the installer rebuilds the pixels from
whatever copy of the game the user owns.

  data/art/baked.json   one entry per Texture2D: container, asset name, regions
  data/art/help.json    one entry per help sprite: name, size, regions
  data/art/font.otf     Source Han Serif SC Light, subset to the glyphs used above
  data/art/OFL.txt      the license the font carries, read back out of the font

The `clip` on each region is resolved here from the measured tight ink box so the
installer never needs the geometry file the dev rounds produced. `jp` is dropped:
the runtime never reads it, and there is no reason to ship source strings.
"""
import io
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
from build_data import GAME, WORK  # noqa: E402

OUT = os.path.join(REPO, "data", "art")
DEV_FONT = os.path.join(WORK, "_shs.otf")
# the three help pages are gameplay screenshots whose boxes straddle hard
# background edges; only the local-median estimate survives them
MEDIAN_HELP = {"resurrection1_740x416", "timerewind1_740x796", "timerewind3_700x740"}
CONTAINER_HINT = {}  # filled from the dev extraction lists below


def _rd(name):
    with io.open(os.path.join(WORK, name), encoding="utf-8") as f:
        return json.load(f)


def _dev_src_containers():
    """`_r68_regions.json` stores its source as `<container>__<name>.png`, which is
    lossy (the extractor replaced characters the filesystem dislikes). Read the real
    names back out of the extraction scripts instead of guessing."""
    want = {}
    p = os.path.join(WORK, "_r68_extract.py")
    with io.open(p, encoding="utf-8") as f:
        body = f.read()
    def remember(name, pair):
        # the region file spells the source with the extractor's own sanitising, so
        # index the true name under both its forms
        for k in (name, _safe(name)):
            want.setdefault(k, pair)

    for container, name in re.findall(r'\("([^"]+\.assets)",\s*"([^"]+)"\)', body):
        remember(name, (container[:-len(".assets")], name))
    p = os.path.join(WORK, "_r68_b_extract.py")
    if os.path.isfile(p):
        with io.open(p, encoding="utf-8") as f:
            bbody = f.read()
        for container, name in re.findall(r'\(\s*"([^"]+\.assets)"\s*,\s*"([^"]+)"\s*\)', bbody):
            remember(name, (container[:-len(".assets")], name))
    return want


def _safe(name):
    """How the dev extractor spelled an asset name as a file name."""
    return re.sub(r"[^\w.\-]+", "_", name)


def build_baked():
    regions = _rd("_r68_regions.json")
    geom = _rd("_r68_geom.json")
    src_names = _dev_src_containers()
    out = []
    for key, spec in sorted(regions.items()):
        container, asset = src_names.get(spec["src"].split("__", 1)[1][:-4], (None, None))
        if not container:
            container = spec["src"].split("__", 1)[0]
            asset = spec["src"].split("__", 1)[1][:-4]
            sys.stderr.write("note: %s resolved from the file name alone\n" % key)
        g = geom.get(key, [])
        rs = []
        for i, r in enumerate(spec["regions"]):
            box = r["box"]
            tight = g[i].get("tight") if i < len(g) else None
            rs.append(_region(r, box, tight))
        out.append({"asset": asset, "container": container, "regions": rs})
    return out


def build_help():
    regions = _rd("_r66_help_regions.json")
    geom = _rd("_r66_help_geom.json")
    out = []
    for key, regs in sorted(regions.items()):
        name, size = key.rsplit("_", 1)
        w, h = (int(v) for v in size.split("x"))
        g = geom.get(key, [])
        method = "median" if key in MEDIAN_HELP else "band"
        rs = []
        for i, r in enumerate(regs):
            tight = g[i].get("tight") if i < len(g) else None
            d = _region(r, r["box"], tight)
            d["method"] = r.get("method", method)
            rs.append(d)
        out.append({"sprite": name, "container": "resources", "width": w, "height": h,
                    "regions": rs})
    return out


def _region(r, box, tight):
    d = {"box": [int(v) for v in box],
         "clip": [int(v) for v in (r.get("clip") or tight or box)],
         "cn": r["cn"]}
    for k in ("method", "color", "stroke", "stroke_color", "grow", "pad", "dil",
              "radius", "alpha_thr", "expand", "expand_y", "strength", "blur",
              "feather", "seed"):
        if k in r:
            d[k] = r[k]
    return d


def subset_font(chars):
    from fontTools import subset
    before = os.path.getsize(DEV_FONT)
    opts = subset.Options()
    opts.drop_tables += ["DSIG", "VORG", "BASE"]
    opts.name_IDs = ["*"]
    opts.layout_features = []
    opts.unicode_subset = True
    font = subset.load_font(DEV_FONT, opts)
    subsetter = subset.Subsetter(opts)
    subsetter.populate(text="".join(sorted(chars)))
    subsetter.subset(font)
    dst = os.path.join(OUT, "font.otf")
    subset.save_font(font, dst, opts)
    from fontTools.ttLib import TTFont
    cmap = set()
    for table in TTFont(dst)["cmap"].tables:
        cmap.update(table.cmap.keys())
    return before, os.path.getsize(dst), [c for c in chars if ord(c) not in cmap]


def main():
    if not os.path.isdir(OUT):
        os.makedirs(OUT)
    baked = build_baked()
    help_ = build_help()
    for path, doc in ((os.path.join(OUT, "baked.json"), baked),
                      (os.path.join(OUT, "help.json"), help_)):
        with io.open(path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(doc, f, ensure_ascii=False, indent=1, sort_keys=True)
            f.write("\n")
        print("%s: %d entries" % (os.path.basename(path), len(doc)))

    chars = set(" -()0123456789:!?%.,/")
    for group in (baked, help_):
        for e in group:
            for r in e["regions"]:
                chars.update(r["cn"])
    before, size, missing = subset_font(chars)
    print("font: %d -> %d bytes (%.1f%%), %d glyph(s)"
          % (before, size, size * 100.0 / before, len(chars)))
    if missing:
        raise SystemExit("subset is missing glyphs: %r" % missing)
    lic = os.path.join(OUT, "OFL.txt")
    if not os.path.isfile(lic):
        raise SystemExit("data/art/OFL.txt is missing - the subset font may not ship "
                         "without the license it came with")
    with io.open(lic, encoding="utf-8") as f:
        if "SIL OPEN FONT LICENSE Version 1.1" not in f.read():
            raise SystemExit("data/art/OFL.txt is not the OFL 1.1 text")
    n_r = sum(len(e["regions"]) for e in baked) + sum(len(e["regions"]) for e in help_)
    print("regions: %d (baked %d / help %d)"
          % (n_r, sum(len(e["regions"]) for e in baked), sum(len(e["regions"]) for e in help_)))
    return 0


if __name__ == "__main__":
    sys.exit(main())

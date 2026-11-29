"""Rebuild the repainted bitmaps on the player's own machine.

Some of this game's text is not in a string table - it is pixels baked into a
bitmap: the town signposts, the `Critical!!` / `Miss!!` sheet of the battle number
atlas, and the screenshots the help book pages are made of. Those are fixed by
erasing the Japanese ink and drawing the Chinese term back into the same slot.

The result is derivative game art, so it is not shipped. What ships is the recipe
(`data/art/*.json`: boxes, colours, replacement strings, a subset font) and this
module, which loads the original texture out of the player's own `.assets`,
repaints it in memory and writes `_tex_cn/` and `_help_cn/` next to the exe.
`BakedTextFixer` and `HelpImageFixer` then swap those files in at runtime exactly
as they do for the developer.

Erase models, chosen per region:

  band    background estimated from the strips either side of the box - right for
          the flat UI panels, which is most of the help pages.
  median  local median filter - the only thing that survives a box straddling a
          hard edge (black cave beside lit rock, banner over a curtain).
  alpha   the asset is a transparent sprite sheet, so glyph pixels are exactly the
          opaque ones; erase means clearing alpha.
  fill    the glyph carries a bevel the ink detector under-calls; mask the whole
          rect and let inpainting rebuild it.
  flatten cv2.inpaint cannot cross a transparent neighbourhood, and the rows above
          and below a sign are a different material, so the rect is rebuilt from
          the left/right strip profiles plus sampled strip texture.

Everything after `band`/`median` needs cv2, and inpainting is load-bearing for all
115 regions, so the bundled interpreter carries opencv.
"""
import io
import json
import os
import re

import numpy as np
import cv2
from PIL import Image, ImageDraw, ImageFont

from .support import TMP_PREFIX, WriteAbort

PROBE = ImageDraw.Draw(Image.new("RGB", (8, 8)))

_PATH_UNSAFE = re.compile(r"[\\/:*?\"<>|\x00]")
_DEVICE = re.compile(r"^(?:con|prn|aux|nul|com[1-9]|lpt[1-9])$", re.I)


def is_safe_output_name(name):
    """A recipe name becomes a filename under `_tex_cn`/`_help_cn`. The save folder is two
    directories up, so nothing a recipe carries may be read as a path."""
    if not isinstance(name, str) or not name or ".." in name or _PATH_UNSAFE.search(name):
        return False
    if name != name.strip() or name.endswith(".") or name == ".":
        return False
    return not any(_DEVICE.match(part) for part in name.split("."))


# ---------------------------------------------------------------- the ink model

def otsu(v):
    """Between-class variance threshold over a 64-bin histogram."""
    hist, edges = np.histogram(v.ravel(), bins=64, range=(0, 256))
    p = hist.astype(np.float64) / max(1, int(hist.sum()))
    centers = (edges[:-1] + edges[1:]) / 2.0
    best, thr = -1.0, 40.0
    w0 = mu0 = 0.0
    mu = float((p * centers).sum())
    for i in range(len(p)):
        w0 += p[i]
        if w0 <= 0 or w0 >= 1:
            continue
        mu0 += p[i] * centers[i]
        s = w0 * (1.0 - w0) * ((mu0 / w0) - ((mu - mu0) / (1.0 - w0))) ** 2
        if s > best:
            best, thr = s, float(centers[i])
    return thr


def _dominant(sub):
    """The panel colour: the most common quantised rgb, lifted a little so that
    anti-aliased edges of the glyph are counted as background."""
    q = (sub // 24 * 24).reshape(-1, 3)
    keys = (q[:, 0].astype(np.int64) << 16) | (q[:, 1].astype(np.int64) << 8) | q[:, 2]
    vals, counts = np.unique(keys, return_counts=True)
    dom = vals[int(np.argmax(counts))]
    return np.array([(dom >> 16) & 255, (dom >> 8) & 255, dom & 255], dtype=np.float64) + 12


def ink_mask(a, box, method="band"):
    """Boolean glyph mask inside `box`, plus the colour the glyphs are drawn in."""
    x0, y0, x1, y1 = box
    H, W = a.shape[0], a.shape[1]
    sub = a[y0:y1, x0:x1]
    if method == "median":
        k = max(9, min(31, (min(sub.shape[0], sub.shape[1]) // 2) | 1))
        bg = cv2.medianBlur(np.ascontiguousarray(sub), k)
        dev = np.abs(sub.astype(np.int16) - bg.astype(np.int16)).max(axis=2).astype(np.float64)
    else:
        subf = sub.astype(np.float64)
        ox0, ox1 = max(0, x0 - 12), min(W, x1 + 12)
        lw, rw = min(6, x0 - ox0), min(6, ox1 - x1)
        left = np.median(a[y0:y1, ox0:x0].astype(np.float64), axis=1) if lw >= 2 else None
        right = np.median(a[y0:y1, x1:ox1].astype(np.float64), axis=1) if rw >= 2 else None
        if left is not None and right is not None:
            t = ((left + right) / 2.0)[:, None, :]
        elif left is not None:
            t = left[:, None, :]
        elif right is not None:
            t = right[:, None, :]
        else:
            t = None
        dev = np.abs(subf - t).max(axis=2) if t is not None else None
        if dev is None or not (0.02 <= (dev > max(24.0, otsu(dev) * 1.15)).mean() <= 0.85):
            dev = np.abs(subf - _dominant(sub)).max(axis=2)
    thr = max(20.0, otsu(dev) * (0.95 if method == "median" else 1.15))
    m = dev > thr
    if m.mean() < 0.02 or m.mean() > 0.9:
        m = dev > max(20.0, float(np.percentile(dev, 88)))
    m = np.asarray(m, dtype=bool)
    if not m.any():
        m = dev >= dev.max()
    # the glyphs are the minority; a mask over most of the box means the two
    # clusters were swapped and erasing it would smear the panel
    if m.mean() > 0.5:
        m = ~m
    sm = dev[m]
    px = sub[m].astype(np.float64)
    col = np.median(px, axis=0)
    if len(px) > 24:
        core = px[sm >= np.percentile(sm, 75)]
        if len(core) > 6:
            col = np.median(core, axis=0)
    return m, col


def fit_font(path, text, maxw, maxh, cap=None):
    """Largest size that still fits the box."""
    hi = int(maxh * 1.35) + 1 if cap is None else cap
    lo, best = 8, 8
    while lo <= hi:
        mid = (lo + hi) // 2
        f = ImageFont.truetype(path, mid)
        bb = PROBE.textbbox((0, 0), text, font=f)
        if (bb[2] - bb[0]) <= maxw and (bb[3] - bb[1]) <= maxh:
            best, lo = mid, mid + 1
        else:
            hi = mid - 1
    return ImageFont.truetype(path, best)


def _erased(rgb, mask_rect, m, dil=1, radius=3.5):
    """cv2.inpaint over one mask, applied to the whole image so a later region's
    background estimate sees the already-cleaned pixels next door."""
    y0, x0, y1, x1 = mask_rect
    img = np.ascontiguousarray(rgb[:, :, ::-1])
    mask = np.zeros(img.shape[:2], np.uint8)
    mask[y0:y1, x0:x1] = m.astype(np.uint8) * 255
    k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5))
    mask = cv2.dilate(mask, k, iterations=int(dil))
    img = cv2.inpaint(img, mask, float(radius), cv2.INPAINT_TELEA)
    return cv2.cvtColor(img, cv2.COLOR_BGR2RGB)


# ---------------------------------------------------------------- baked textures

def paint_baked(im, regions, font_path):
    """`im` is a PIL image (RGBA for the sprite sheets, RGB for the scene
    textures); returns a PIL image of the same mode."""
    has_a = im.mode == "RGBA"
    rgb = np.asarray(im.convert("RGB")).copy()
    al = np.asarray(im.split()[-1]).copy() if has_a else None
    H, W = rgb.shape[:2]
    for r in regions:
        bx0, by0, bx1, by1 = [int(v) for v in r["box"]]
        x0, y0, x1, y1 = [int(v) for v in r["clip"]]
        x0, y0 = max(0, x0), max(0, y0)
        x1, y1 = min(W, x1), min(H, y1)
        if x1 - x0 < 4 or y1 - y0 < 4:
            continue
        bw, bh = x1 - x0, y1 - y0
        f = fit_font(font_path, r["cn"], bw + int(r.get("grow", max(40, bw))), bh)
        bb = PROBE.textbbox((0, 0), r["cn"], font=f)
        tw, th = bb[2] - bb[0], bb[3] - bb[1]
        cx = (bx0 + bx1) // 2
        tx = cx - tw // 2 - bb[0]
        ty = y0 + (bh - th) // 2 - bb[1]
        pad = int(r.get("pad", 3))
        # the mask follows the ink rect, not the draw origin: textbbox carries a
        # large top bearing and masking it would eat the wall above the sign
        ix0, iy0 = cx - tw // 2, y0 + (bh - th) // 2
        mx0 = max(0, min(x0, ix0) - pad)
        my0 = max(0, min(y0, iy0) - pad)
        mx1 = min(W, max(x1, ix0 + tw) + pad)
        my1 = min(H, max(y1, iy0 + th) + pad)
        method = r.get("method", "band")
        if method == "alpha":
            m = al[my0:my1, mx0:mx1] > int(r.get("alpha_thr", 24))
            k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5))
            m = cv2.dilate(np.asarray(m, np.uint8) * 255, k, iterations=1) > 0
            sub = al[my0:my1, mx0:mx1]
            sub[m] = 0
            al[my0:my1, mx0:mx1] = sub
        elif method == "flatten":
            if not _flatten(rgb, al, has_a, (mx0, my0, mx1, my1), r):
                continue
        else:
            m = (np.ones((my1 - my0, mx1 - mx0), bool) if method == "fill"
                 else ink_mask(rgb, (mx0, my0, mx1, my1), method)[0])
            rgb = _erased(rgb, (my0, mx0, my1, mx1), m, r.get("dil", 1), r.get("radius", 3.5))
        col = tuple(int(v) for v in r.get("color", (250, 250, 250)))
        canvas = Image.fromarray(rgb)
        if has_a:
            canvas = Image.merge("RGBA", tuple(canvas.split()) + (Image.fromarray(al),))
        d = ImageDraw.Draw(canvas)
        sw = int(r.get("stroke", 0))
        if sw:
            sc = tuple(int(v) for v in r.get("stroke_color", (20, 20, 24)))
            d.text((tx, ty), r["cn"], font=f, fill=col + (255,), stroke_width=sw,
                   stroke_fill=sc + (255,))
        else:
            d.text((tx, ty), r["cn"], font=f, fill=col + (255,) if has_a else col)
        arr = np.asarray(canvas)
        rgb = arr[:, :, :3].copy()
        if has_a:
            al = arr[:, :, 3].copy()
    return Image.fromarray(arr, "RGBA" if has_a else "RGB")


def _flatten(rgb, al, has_a, rect, r):
    """Rebuild a rect from the strips either side of it. Returns False when there
    is not enough strip to work with, in which case the region is left alone."""
    mx0, my0, mx1, my1 = rect
    H, W = rgb.shape[:2]
    ex = int(r.get("expand", 16))
    ey = int(r.get("expand_y", 4))
    lx0, lx1 = max(0, mx0 - ex), mx0
    rx0, rx1 = mx1, min(W, mx1 + ex)
    ok = (al > 8) if has_a else np.ones((H, W), bool)
    ys = np.arange(max(0, my0 - ey), min(H, my1 + ey))
    if len(ys) < 2 or lx1 - lx0 < 3 or rx1 - rx0 < 3:
        return False
    Lm = np.full((len(ys), 3), np.nan)
    Rm = np.full((len(ys), 3), np.nan)
    pool = []
    for j, y in enumerate(ys):
        for ax0, ax1, M in ((lx0, lx1, Lm), (rx0, rx1, Rm)):
            p = rgb[y, ax0:ax1][ok[y, ax0:ax1]].astype(np.float64)
            if len(p) >= 4:
                mu = p.mean(axis=0)
                M[j] = mu
                pool.append(p - mu)
    if not pool or np.all(np.isnan(Lm)) or np.all(np.isnan(Rm)):
        return False
    idx = np.arange(len(ys), dtype=np.float64)

    def smooth(M):
        out = np.empty_like(M)
        for c in range(3):
            v = M[:, c]
            good = ~np.isnan(v)
            out[:, c] = np.interp(idx, idx[good], v[good])
        return out

    Lf, Rf = smooth(Lm), smooth(Rm)
    hh, ww = my1 - my0, mx1 - mx0
    sel = np.arange(my0, my1) - ys[0]
    fx = (np.arange(ww, dtype=np.float64) + 0.5) / ww
    lr = Lf[sel][:, None, :] * (1.0 - fx[None, :, None]) + Rf[sel][:, None, :] * fx[None, :, None]
    devs = np.concatenate(pool, 0)
    rng = np.random.default_rng(int(r.get("seed", 1234)))
    pick = devs[rng.integers(0, len(devs), (hh, ww))]
    patch = np.clip(lr + pick * float(r.get("strength", 0.9)), 0, 255).astype(np.uint8)
    rgb[my0:my1, mx0:mx1] = cv2.GaussianBlur(patch, (0, 0), float(r.get("blur", 1.0)))
    ft = int(r.get("feather", 0))
    if ft:
        # the synthetic patch always reads smoother than the real wall; blurring
        # the ring around it softens the seam
        fy0, fy1 = max(0, my0 - ft), min(H, my1 + ft)
        fx0, fx1 = max(0, mx0 - ft), min(W, mx1 + ft)
        band = rgb[fy0:fy1, fx0:fx1].copy()
        blurred = cv2.GaussianBlur(band, (0, 0), max(1.0, ft * 0.7))
        frame = np.ones(band.shape[:2], bool)
        frame[my0 - fy0:my1 - fy0, mx0 - fx0:mx1 - fx0] = False
        band[frame] = blurred[frame]
        rgb[fy0:fy1, fx0:fx1] = band
    return True


# ---------------------------------------------------------------- help pages

def paint_help(im, regions, font_path):
    """Help book pages are RGB gameplay screenshots. Unlike the signposts these
    have no colour in the recipe: it is sampled from the Japanese ink, and if the
    sampled value renders as a watermark because small glyphs are mostly
    anti-aliasing, the drawn result is measured and redrawn once."""
    a = np.asarray(im.convert("RGB")).copy()
    a0 = a.copy()
    H, W = a.shape[:2]
    for r in regions:
        x0, y0, x1, y1 = [int(v) for v in r["clip"]]
        x0, y0 = max(0, x0), max(0, y0)
        x1, y1 = min(W, x1), min(H, y1)
        if x1 - x0 < 4 or y1 - y0 < 4:
            continue
        bw, bh = x1 - x0, y1 - y0
        f = fit_font(font_path, r["cn"], bw + int(r.get("grow", max(40, bw))), bh)
        bb = PROBE.textbbox((0, 0), r["cn"], font=f)
        tw, th = bb[2] - bb[0], bb[3] - bb[1]
        tx = x0 + (bw - tw) // 2 - bb[0]
        ty = y0 + (bh - th) // 2 - bb[1]
        pad = int(r.get("pad", 3))
        # clean the union of the old box and the new one, otherwise Chinese
        # glyphs running wider than the Japanese leave its edges behind
        mx0 = max(0, min(x0, tx) - pad)
        my0 = max(0, min(y0, ty) - pad)
        mx1 = min(W, max(x1, tx + tw) + pad)
        my1 = min(H, max(y1, ty + th) + pad)
        m, col = ink_mask(a, (mx0, my0, mx1, my1), r.get("method", "band"))
        a = _erased(a, (my0, mx0, my1, mx1), m)
        if r.get("color"):
            col = tuple(int(round(v)) for v in r["color"])
        else:
            col = tuple(int(round(v)) for v in col)
        draw_im = Image.fromarray(a)
        d = ImageDraw.Draw(draw_im)
        d.text((tx, ty), r["cn"], font=f, fill=col)
        a = np.asarray(draw_im)
        if not r.get("color"):
            _recontrast(a, a0, m, (mx0, my0, mx1, my1), (tx, ty, tw, th), col, d, f, r["cn"])
            a = np.asarray(draw_im)
    return Image.fromarray(a, "RGB")


def _recontrast(a, a0, m, mask_rect, drawn, col, d, f, text):
    """A small glyph lands as mostly anti-aliased pixels, so the colour sampled
    from the Japanese ink is not the colour that reaches the panel. Compare the
    contrast the Chinese achieved with the contrast the Japanese had and, if it
    came out a watermark, push the colour away from the background and redraw."""
    mx0, my0, mx1, my1 = mask_rect
    W = a.shape[1]
    ux = a0[my0:my1, mx0:mx1].astype(np.float64).mean(axis=2)
    tx, ty, tw, th = drawn
    bx0, by0 = max(0, tx), max(0, ty)
    bx1, by1 = min(W, tx + tw), min(a.shape[0], ty + th)
    if not (ux.shape == m.shape and m.sum() >= 8 and (~m).sum() >= 40
            and bx1 - bx0 > 3 and by1 - by0 > 3):
        return col
    base = float(np.median(ux[~m]))
    c_jp = base - float(np.percentile(ux[m], 3))
    cn_l = a[by0:by1, bx0:bx1].astype(np.float64).mean(axis=2)
    c_cn = base - float(np.percentile(cn_l, 3))
    if not (c_jp > 45.0 and c_cn < 0.75 * c_jp):
        return col
    t = min(2.2, (0.9 * c_jp) / max(8.0, c_cn))
    col = tuple(int(max(0, min(255, round(base + (v - base) * t)))) for v in col)
    d.text((tx, ty), text, font=f, fill=col)
    return col


# ---------------------------------------------------------------- driving it

def load_recipes(art_dir):
    out = {}
    for name in ("baked.json", "help.json"):
        p = os.path.join(art_dir, name)
        if not os.path.isfile(p):
            return None, "%s is missing from data/art" % name
        with io.open(p, encoding="utf-8-sig") as f:
            out[name] = json.load(f)
        if not isinstance(out[name], list):
            return None, "data/art/%s is not a list of recipes" % name
    font = os.path.join(art_dir, "font.otf")
    if not os.path.isfile(font):
        return None, "data/art/font.otf is missing"
    return (out["baked.json"], out["help.json"], font), None


def _load_container(game, container, log):
    import UnityPy
    for rel in ("", "StreamingAssets", os.path.join("StreamingAssets", "Files")):
        p = os.path.join(game.data, rel, container + ".assets")
        if os.path.isfile(p):
            try:
                return UnityPy.load(p)
            except Exception as e:
                log.fail("读不到 %s.assets：%s" % (container, e))
                return None
    log.say("  [?] 这份游戏里没有 %s.assets - 依赖它的图片跳过" % container)
    return None


def _names(env, want, types=("Texture2D",)):
    """name -> reader for every object UnityPy can name without decoding it.
    `peek_name` walks the type tree only, so a 150 MB `resources.assets` stays a
    metadata scan rather than a texture decode. Names repeat across types (two
    Sprites in `resources.assets` are both called `resurrection1`), hence the
    type filter."""
    out = {}
    for obj in env.objects:
        if obj.type.name not in types:
            continue
        try:
            name = obj.peek_name()
        except Exception:
            continue
        if name in want:
            out.setdefault(name, obj)
    return out


def _pick_images(env, want, mode, log, label):
    found = {}
    for name, obj in _names(env, want, ("Texture2D",)).items():
        try:
            im = obj.read().image
        except Exception as e:
            log.fail("%s %s 解不出来：%s" % (label, name, type(e).__name__))
            continue
        found[name] = im.convert(mode) if im.mode != mode else im
    return found


def generate(game, art_dir, log, store=None):
    """Write `_tex_cn/` and `_help_cn/` under the game root. Returns the number of
    pngs laid down. Never raises: a game we cannot read art from is a game that
    simply keeps its original pictures."""
    recipes, err = load_recipes(art_dir)
    if err:
        log.fail(err + " - 跳过图内文字重绘")
        return 0
    baked, help_, font_path = recipes
    written = 0
    try:
        written += _gen_baked(game, baked, font_path, log, store)
    except Exception as e:
        log.fail("烘焙招牌重绘未完成：%s: %s" % (type(e).__name__, e))
    try:
        written += _gen_help(game, help_, font_path, log, store)
    except Exception as e:
        log.fail("帮助插图重绘未完成：%s: %s" % (type(e).__name__, e))
    if not written:
        log.say("  [!] 没有生成任何图片汉化，游戏会用回原图")
    return written


def _gen_baked(game, baked, font_path, log, store):
    by_container = {}
    for e in baked:
        by_container.setdefault(e["container"], []).append(e)
    want_mode = "RGBA"
    written = 0
    out_dir = os.path.join(game.root, "_tex_cn")
    for container, entries in sorted(by_container.items()):
        env = _load_container(game, container, log)
        if env is None:
            continue
        want = {e["asset"]: e for e in entries}
        found = _pick_images(env, want, want_mode, log, container)
        del env
        for e in entries:
            im = found.get(e["asset"])
            if im is None:
                log.say("  [?] 这份游戏里没有贴图 %s，跳过" % e["asset"])
                continue
            try:
                out = paint_baked(im, e["regions"], font_path)
            except Exception as ex:
                log.fail("%s 重绘失败：%s: %s" % (e["asset"], type(ex).__name__, ex))
                continue
            written += _save_png(out, out_dir, e["asset"], store, log,
                                 "贴图 %s -> _tex_cn" % e["asset"])
    return written


def _gen_help(game, help_, font_path, log, store):
    written = 0
    out_dir = os.path.join(game.root, "_help_cn")
    by_container = {}
    for e in help_:
        by_container.setdefault(e.get("container", "resources"), []).append(e)
    for container, entries in sorted(by_container.items()):
        env = _load_container(game, container, log)
        if env is None:
            continue
        want = {e["sprite"] for e in entries}
        # the size is part of the recipe key: `resurrection1` is both a 740x416
        # book page and a 160x160 icon, and painting the page onto the icon is
        # exactly what HelpImageFixer's size gate refuses to swap
        need = {(e["sprite"], e["width"], e["height"]): e for e in entries}
        found = {}
        for name, obj in _names(env, want, ("Sprite",)).items():
            try:
                s = obj.read()
                r = s.m_Rect
                im = s.image
            except Exception as e:
                log.fail("%s 解不出来：%s" % (name, type(e).__name__))
                continue
            key = (name, int(r.width), int(r.height))
            if key in need and key not in found:
                found[key] = im.convert("RGB") if im.mode != "RGB" else im
        del env
        for key, e in need.items():
            im = found.get(key)
            if im is None:
                log.say("  [?] 这份游戏里没有插图 %s %dx%d，跳过" % (key[0], key[1], key[2]))
                continue
            try:
                out = paint_help(im, e["regions"], font_path)
            except Exception as ex:
                log.fail("%s 重绘失败：%s: %s" % (key[0], type(ex).__name__, ex))
                continue
            written += _save_png(out, out_dir, key[0], store, log,
                                 "插图 %s -> _help_cn" % key[0])
    return written


def _save_png(im, out_dir, name, store, log, what):
    """Encode once into memory, skip if the file already holds those bytes, and
    otherwise land it through a staged replace so a crash cannot leave a
    half-written png the game would try to load."""
    buf = io.BytesIO()
    im.save(buf, format="PNG", optimize=True)
    raw = buf.getvalue()
    if not is_safe_output_name(name):
        log.fail("配方里的名字 %r 不能当文件名用，这张已跳过" % (name,))
        return 0
    dst = os.path.join(out_dir, name + ".png")
    had = os.path.isfile(dst)
    if had:
        with io.open(dst, "rb") as f:
            if f.read() == raw:
                return 0
        # A png the player already had gets a real backup copy: record_added would
        # make restore() delete a file this run did not create.
        if store is not None:
            store.protect(dst)
    if not os.path.isdir(out_dir):
        os.makedirs(out_dir)
    tmp = os.path.join(out_dir, TMP_PREFIX + name + ".tmp")
    try:
        with io.open(tmp, "wb") as f:
            f.write(raw)
            f.flush()
            os.fsync(f.fileno())
        os.replace(tmp, dst)
    except OSError as e:
        try:
            if os.path.isfile(tmp):
                os.remove(tmp)
        except OSError:
            pass
        raise WriteAbort("写入失败 %s: %s" % (dst, e))
    if store is not None and not had:
        store.record_added(dst)
    log.ok(what)
    return 1

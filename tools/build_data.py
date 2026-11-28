"""Regenerate everything under data/ from the working translation tree.

Run from the developer machine only (it reads the local game install). It writes:

  data/tables/<name>.json       key -> Simplified Chinese, for each chinese_s_* bundle
  data/dialogue/<name>.txt      our script text, UTF-8, no BOM, CRLF preserved
  data/dll_literals.json        ordered #US string-heap replacements (must stay length-exact)
  data/known_good.json          SHA-256 gate: original and expected-after-install hashes
"""
import glob
import io
import json
import os
import re
import sys

def _dev_paths():
    """Developer-only locations. Never committed: tools/dev_paths.json is gitignored, and the
    environment variables exist so CI or another machine can point at its own copy."""
    here = os.path.dirname(os.path.abspath(__file__))
    cfg = {}
    p = os.path.join(here, "dev_paths.json")
    if os.path.isfile(p):
        with io.open(p, encoding="utf-8") as f:
            cfg = json.load(f)

    def get(key, default=None):
        return os.environ.get("GH2DEV_" + key.upper()) or cfg.get(key) or default

    game = get("game")
    if not game:
        raise SystemExit("set tools/dev_paths.json (or GH2DEV_GAME) to your game install folder")
    work = get("work", os.path.join(game, "_translation_work"))
    return game, work


GAME, WORK = _dev_paths()
REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

LIVE_MSGS = os.path.join(GAME, "GuiltyHell2_alpha_Data", "StreamingAssets", "Files", "Messages", "Chinese_s")
LIVE_BUNDLES = os.path.join(GAME, "GuiltyHell2_alpha_Data", "StreamingAssets", "GH2Bundles")
LIVE_BUNDLES2 = os.path.join(GAME, "Assets", "StreamingAssets", "GH2Bundles")
BACKUP_BUNDLES = os.path.join(WORK, "backup_bundles")
BACKUP_DLL = os.path.join(WORK, "backup_managed", "Assembly-CSharp.dll")


def sha(path):
    import hashlib
    h = hashlib.sha256()
    with io.open(path, "rb") as f:
        for c in iter(lambda: f.read(1 << 20), b""):
            h.update(c)
    return h.hexdigest()


def write_json(path, obj):
    d = os.path.dirname(path)
    if not os.path.isdir(d):
        os.makedirs(d)
    with io.open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(obj, f, ensure_ascii=False, indent=1)


def bundle_rows(path):
    """Read a chinese_s_* bundle into {key: value} with the same UnityPy walk the installer uses."""
    import UnityPy
    env = UnityPy.load(path)
    rows = {}
    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        try:
            tree = obj.read_typetree()
        except Exception:
            continue
        d = tree.get("dictionary") if isinstance(tree, dict) else None
        if isinstance(d, dict) and isinstance(d.get("list"), list):
            for it in d["list"]:
                rows[str(it.get("Key"))] = str(it.get("Value"))
            break
    del env
    return rows


def build_tables():
    """Export each table as the diff between the player's live bundle and its untouched original.

    Reading the live bundle (rather than copying the intermediate bundle_tr/*.json drafts) is what
    makes the shipped data complete: several rounds added rows straight into the bundles after those
    drafts were written, and the installer only ever patches keys it can actually see.
    """
    import shutil
    tdir = os.path.join(REPO, "data", "tables")
    if os.path.isdir(tdir):
        shutil.rmtree(tdir)
    os.makedirs(tdir)
    stats = []
    for src in sorted(os.listdir(LIVE_BUNDLES)):
        if not src.startswith("chinese_s_"):
            continue
        if "." in src:  # *.pre_r26merge sidecars live in that folder too
            continue
        lp = os.path.join(LIVE_BUNDLES, src)
        lp2 = os.path.join(LIVE_BUNDLES2, src)
        if os.path.isfile(lp2) and sha(lp) != sha(lp2):
            raise SystemExit("%s: the two live copies differ - reconcile before exporting" % src)
        live = bundle_rows(lp)
        orig_path = os.path.join(BACKUP_BUNDLES, src)
        orig = bundle_rows(orig_path) if os.path.isfile(orig_path) else None
        base_path = os.path.join(WORK, "bundle_tr", src[len("chinese_s_"):] + ".json")
        base = {}
        if os.path.isfile(base_path):
            with io.open(base_path, encoding="utf-8") as f:
                d = json.load(f)
            base = d if isinstance(d, dict) else dict(d.get("pairs", []))
        values = {}
        for k, v in live.items():
            if orig is None:
                # without an untouched original we can only ship what the drafts already agreed on
                if base.get(k) == v and v.strip():
                    values[k] = v
            elif k not in orig or orig[k] != v:
                # a whitespace-only value is a deliberate blank-out, not a gap: keep it verbatim
                values[k] = v
        extra = 0
        for k, v in base.items():
            if k in values or not isinstance(v, str) or not v.strip() or k.startswith("_"):
                continue
            if live.get(k) == v:
                values[k] = v
                extra += 1
        write_json(os.path.join(tdir, src[len("chinese_s_"):] + ".json"),
                   {"values": values})
        if not values:
            os.remove(os.path.join(tdir, src[len("chinese_s_"):] + ".json"))
            out_note = "no rows"
        else:
            out_note = None
        stats.append((src, len(live), len(values), extra, out_note))
    return stats


def main():
    out = []
    # --- tables
    tdir = os.path.join(REPO, "data", "tables")
    stats = build_tables()
    shipped = [s for s in stats if s[2]]
    out.append("tables: %d files, %d rows total" % (len(shipped), sum(s[2] for s in stats)))
    for src, total, picked, extra, note in stats:
        out.append("  %s: %d/%d rows (%d only from the drafts)%s" %
                   (src, picked, total, extra, " - " + note if note else ""))

    # --- dialogue
    ddir = os.path.join(REPO, "data", "dialogue")
    if not os.path.isdir(ddir):
        os.makedirs(ddir)
    total = 0
    for src in sorted(glob.glob(os.path.join(LIVE_MSGS, "*.txt"))):
        with io.open(src, "rb") as f:
            raw = f.read()
        if raw[:3] == b"\xef\xbb\xbf":
            raw = raw[3:]
        text = raw.decode("utf-8")
        assert "\x00" not in text
        with io.open(os.path.join(ddir, os.path.basename(src)), "wb") as f:
            f.write(raw)
        total += 1
    out.append("dialogue: %d files" % total)

    # --- literal rows are produced by extract_dll_literals.py; only sanity-check them here
    with io.open(os.path.join(REPO, "data", "dll_literals.json"), encoding="utf-8") as f:
        rows = json.load(f)["rows"]
    bad = [r for r in rows if len(r["from"]) != len(r["to"])]
    out.append("dll_literals: %d rows, %d length mismatch" % (len(rows), len(bad)))

    # --- known good hashes
    live_dll = os.path.join(GAME, "GuiltyHell2_alpha_Data", "Managed", "Assembly-CSharp.dll")
    files = {
        "Assembly-CSharp.dll": {
            "pristine_sha256": sha(BACKUP_DLL),
            "patched_sha256": sha(live_dll),
            "size_pristine": os.path.getsize(BACKUP_DLL),
        },
    }
    for t in sorted(os.listdir(tdir)):
        bundle = "chinese_s_" + t[:-5]
        lp = os.path.join(LIVE_BUNDLES, bundle)
        bp = os.path.join(BACKUP_BUNDLES, bundle)
        if not os.path.isfile(lp):
            continue
        rec = {"patched_sha256": sha(lp), "size": os.path.getsize(lp)}
        rec["pristine_sha256"] = sha(bp) if os.path.isfile(bp) else None
        files[bundle] = rec
    write_json(os.path.join(REPO, "data", "known_good.json"),
               {"comment": "SHA-256 values measured on the game version this MOD was built for",
                "files": files})
    have = sum(1 for k, v in files.items() if k.startswith("chinese_s_") and v.get("pristine_sha256"))
    out.append("known_good: %d bundle entries (%d with an original hash)" %
              (sum(1 for k in files if k.startswith("chinese_s_")), have))

    with io.open(os.path.join(WORK, "_modrepo_build", "_data_report.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out))
    print("\n".join(out).encode(sys.stdout.encoding or "utf-8", "replace").decode(sys.stdout.encoding or "utf-8", "replace"))


if __name__ == "__main__":
    main()

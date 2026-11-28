"""Collect every #US-heap string edit that was applied to Assembly-CSharp.dll, in the order the
individual passes actually ran (file mtime).

Rows are kept in order and are NOT flattened: pass 7 turns a game literal into Chinese, and a
later pass repairs that Chinese again. The installer replays the list in the same order, so the
chain reproduces itself. Each row replaces every heap entry whose text equals `from`.
"""
import ast
import io
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from build_data import WORK  # dev-only location, see tools/dev_paths.json

REPO = os.path.dirname(HERE)
OUTDIR = os.path.join(REPO, "data")

FILES = ["patch_assembly_ui.py"] + ["patch_assembly_ui%d.py" % i for i in range(2, 9)] + \
        ["_r26_fix_hh_day.py", "revert_anim_strings.py"]


def literal_lists(tree):
    """All (name, list-of-tuples) assignments whose value is a literal list of 2-item pairs."""
    out = []
    for node in tree.body:
        if isinstance(node, ast.Assign) and isinstance(node.value, (ast.List,)):
            try:
                val = ast.literal_eval(node.value)
            except Exception:
                continue
            if isinstance(val, list) and all(isinstance(i, (tuple, list)) and len(i) == 2 for i in val) and val:
                names = [t.id for t in node.targets if isinstance(t, ast.Name)]
                out.append((names, val))
    return out


def pad_to(src, dst):
    if len(dst) > len(src):
        raise SystemExit("replacement longer than source: %r -> %r" % (src, dst))
    return dst + " " * (len(src) - len(dst))


def main():
    rows = []
    report = []
    for name in sorted(FILES, key=lambda n: os.path.getmtime(os.path.join(WORK, n))):
        path = os.path.join(WORK, name)
        if not os.path.exists(path):
            report.append("MISSING %s" % name)
            continue
        with io.open(path, encoding="utf-8") as f:
            src_text = f.read()
        tree = ast.parse(src_text)
        lists = literal_lists(tree)
        pairs = None
        for names, val in lists:
            if set(names) & {"PAIRS", "MAP", "REPL"}:
                pairs = val
                break
        if pairs is None:
            for names, val in lists:
                if set(names) & {"RAW"}:
                    pads = "' ' * (len(en) - len(zh))" in src_text or "' ' * (len(jp) - len(zh))" in src_text
                    pairs = [(a, pad_to(a, b) if pads else b) for a, b in val]
                    break
        if pairs is None:
            for names, val in lists:
                if set(names) & {"REVERT"}:
                    pairs = [(a, b) for a, b in val]
                    break
        if pairs is None:
            report.append("NO PAIR LIST: %s -> %s" % (name, [n for n, _ in lists]))
            continue
        for a, b in pairs:
            assert len(a) == len(b), (name, a, b)
            rows.append({"pass": name, "from": a, "to": b})
        report.append("%-24s rows=%3d" % (name, len(pairs)))

    # _r65_patch_dlg.py keeps its two Content-Pack prompts in scalars (T1/N1, T2/N2) instead of a
    # list, so it needs its own pass.
    extra = "_r65_patch_dlg.py"
    with io.open(os.path.join(WORK, extra), encoding="utf-8") as f:
        tree = ast.parse(f.read())
    scalars = {}
    for node in tree.body:
        if isinstance(node, ast.Assign) and isinstance(node.value, ast.Constant) and isinstance(node.value.value, str):
            for t in node.targets:
                if isinstance(t, ast.Name) and re.match(r"^[TN]\d$", t.id):
                    scalars[t.id] = node.value.value
    n = 0
    for i in range(1, 10):
        if "T%d" % i in scalars and "N%d" % i in scalars:
            a, b = scalars["T%d" % i], scalars["N%d" % i]
            assert len(a) == len(b), (extra, a, b)
            rows.append({"pass": extra, "from": a, "to": b})
            n += 1
    report.append("%-24s rows=%3d" % (extra, n))

    table = {"_comment": "ordered #US-heap string edits, replayed in this order by the installer",
             "rows": rows}
    with io.open(os.path.join(OUTDIR, "dll_literals.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(table, f, ensure_ascii=False, indent=1)
    report.append("")
    report.append("total rows: %d   distinct sources: %d" % (len(rows), len({r["from"] for r in rows})))
    outdir = os.environ.get("GH2DEV_REPORT_DIR") or os.path.join(WORK, "_modrepo_build")
    if os.path.isdir(outdir):
        with io.open(os.path.join(outdir, "_literals_report.txt"), "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(report))
    print(("\n".join(report)).encode(sys.stdout.encoding or "utf-8", "replace").decode(sys.stdout.encoding or "utf-8", "replace"))


if __name__ == "__main__":
    main()

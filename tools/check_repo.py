"""Gate: refuse to publish anything that is a game artifact or leaks the author's machine.

Run before every commit:  python tools/check_repo.py
Exit code 1 means "do not push".
"""
import io
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

BAD_EXT = {".dll", ".exe", ".unity3d", ".assets", ".gh2p", ".otf", ".ttf", ".png", ".jpg",
           ".jpeg", ".bmp", ".webp", ".wav", ".mp3", ".ogg", ".mp4", ".zip", ".7z", ".rar",
           ".dat", ".bin", ".il2cpp", ".sbsar", ".tga", ".psd"}
SKIP_DIR = {".git", "bin", "obj", "__pycache__", "dist", "build", "app", "MOD-backup", ".venv"}
# gitignored, but they sit on disk while we work
SKIP_FILE = {"install-log.txt", "dev_paths.json"}
OK_NOEXT = {"LICENSE", "NOTICE", ".gitignore", ".gitattributes"}
MAX_BYTES = 2 * 1024 * 1024

# One controlled exception to the binary ban: the subset font the install-time repaint
# needs. It is Adobe Source Han Serif under the SIL Open Font License, cut down to the
# glyphs our own Chinese strings use, and it may only ship while its licence text sits
# beside it and says what it is. Nothing from the game ever qualifies for this list.
LICENSED_ASSETS = {
    "data/art/font.otf": {"max": 400 * 1024,
                          "license": "data/art/OFL.txt",
                          "marker": "SIL OPEN FONT LICENSE"},
}

def _local_names():
    """This machine's own account names, read from the environment at run time.

    The checker is committed to a public repository, so hardcoding the identifier it is meant to
    catch would make the checker the leak. Nothing here stores it; the pattern is rebuilt per run.
    """
    out = set()
    for v in (os.environ.get("USERNAME"), os.environ.get("USER"),
              os.path.basename(os.path.expanduser("~"))):
        v = (v or "").strip()
        if len(v) >= 4 and re.fullmatch(r"[A-Za-z0-9_.\-]+", v):
            out.add(v)
    return out


_LOCAL = _local_names()

PRIVACY = [
    # one or two backslashes: a python source literal writes "C:\\Users", prose writes "C:\Users".
    # Program Files is deliberately not here - naming the generic windows folder in advice text is
    # not a leak, naming a personal path is.
    re.compile(r"[A-Za-z]:\\{1,2}(Users|Games)", re.I),
    re.compile("|".join(r"\b%s\b" % re.escape(w) for w in sorted(_LOCAL))) if _LOCAL
    else re.compile(r"(?!)"),
    re.compile(r"github_pat_[0-9A-Za-z_]{8,}"),
    re.compile(r"ghp_[0-9A-Za-z]{20,}"),
    re.compile(r"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}"),
]
ALLOWED_EMAILLESS = re.compile(r"(?:^#|^\s*\*\*(?:发|联系))")


def licensed_asset_problems(rel, size):
    """The font is admitted only while it stays small and stays licensed."""
    rule = LICENSED_ASSETS[rel]
    out = []
    if size > rule["max"]:
        out.append("%s: %d bytes exceeds the %d KB cap set for the bundled font"
                   % (rel, size, rule["max"] // 1024))
    lp = os.path.join(ROOT, *rule["license"].split("/"))
    if not os.path.isfile(lp):
        out.append("%s: 随附字体缺少许可证文件 %s" % (rel, rule["license"]))
        return out
    with io.open(lp, "rb") as f:
        text = f.read().decode("utf-8", "replace")
    if rule["marker"] not in text:
        out.append("%s: %s 里没有许可证标记 %r" % (rel, rule["license"], rule["marker"]))
    return out


def main():
    problems = []
    scanned = 0
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIR]
        for name in filenames:
            full = os.path.join(dirpath, name)
            rel = os.path.relpath(full, ROOT).replace("\\", "/")
            ext = os.path.splitext(name)[1].lower()
            size = os.path.getsize(full)
            scanned += 1
            if rel in LICENSED_ASSETS:
                problems += licensed_asset_problems(rel, size)
                continue
            if ext in BAD_EXT:
                problems.append("%s: refused extension %s (%d bytes) - a game/asset artifact may not be published" % (rel, ext, size))
                continue
            if name in SKIP_FILE:
                continue
            if size > MAX_BYTES:
                problems.append("%s: %d bytes exceeds the 2 MB source-file limit" % (rel, size))
                continue
            if ext not in (".py", ".cs", ".md", ".json", ".txt", ".bat", ".csproj", ".gitignore", ".yml") \
                    and name not in OK_NOEXT:
                problems.append("%s: unexpected file type %r - add it to the allow list only if it is ours" % (rel, ext))
                continue
            with io.open(full, "rb") as f:
                raw = f.read()
            if b"\0" in raw[:4096]:
                problems.append("%s: contains NUL bytes, looks binary" % rel)
                continue
            try:
                text = raw.decode("utf-8")
            except UnicodeDecodeError:
                problems.append("%s: not valid UTF-8" % rel)
                continue
            for pat in PRIVACY:
                for m in pat.finditer(text):
                    line = text[:m.start()].count("\n") + 1
                    if name == os.path.basename(__file__) and pat.pattern.startswith("[A-Za-z]:"):
                        continue  # this file has to name the patterns it forbids
                    problems.append("%s:%d: leaks a local path / credential / address: %r" % (rel, line, m.group(0)))

    print("scanned %d files" % scanned)
    if problems:
        print("\n".join(problems))
        print("BLOCKED: %d problem(s)" % len(problems))
        return 1
    print("clean: no game artifacts, no local paths, no credentials")
    return 0


if __name__ == "__main__":
    sys.exit(main())

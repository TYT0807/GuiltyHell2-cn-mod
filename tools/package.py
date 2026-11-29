"""Assemble the release archive: dist/GuiltyHell2Mod.zip.

The zip is the whole player-facing product. It mirrors the repository layout so install.bat finds
data/ and app/ where src/gh2mod expects them, and it carries its own Python runtime (plus UnityPy)
so nobody has to install anything:

  GuiltyHell2Mod/
    install.bat  restore.bat  README.md  LICENSE  NOTICE
    data/      tables/ dialogue/ art/ dll_literals.json known_good.json
    docs/      CHANGES.md FORMATS.md
    src/gh2mod/  the installer sources
    app/       gh2il.exe  GH2EncyTabs.dll  runtime/

Dev-only inputs are cached under the work folder (tools/dev_paths.json -> "cache"):
python-3.12.8-embed-amd64.zip and a `pip --target` tree holding UnityPy, numpy and opencv.

Run with the dev venv interpreter:  python tools/package.py
"""
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import urllib.request
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
from build_data import GAME, WORK, sha  # noqa: E402

PY_ZIP_URL = "https://www.python.org/ftp/python/3.12.8/python-3.12.8-embed-amd64.zip"
# UnityPy reads the player's own .assets; opencv erases the baked glyphs. The
# install-time art step (src/gh2mod/artgen.py) cannot run without both, and
# opencv-python-headless drags in the numpy that cv2 and artgen both need.
# opencv 5.0.0.93 is the exact build the 115 repaint regions were checked against.
DEPS = ["UnityPy==1.25.4", "opencv-python-headless==5.0.0.93"]
MARKERS = ["UnityPy", "cv2"]
# entries the embeddable runtime needs so that `-m gh2mod` and `import UnityPy` both resolve
PTH = "python312.zip\n.\n..\\..\\src\nLib\\site-packages\n\nimport site\n"

CACHE = os.path.join(WORK, "_modrepo_build", "dl")
DIST = os.path.join(REPO, "dist")
STAGE = os.path.join(DIST, "GuiltyHell2Mod")
TOP = ["install.bat", "restore.bat", "README.md", "LICENSE", "NOTICE"]
SKIP_DIRS = ("__pycache__", "bin", "Include", "Scripts")
# opencv's video-capture backend: 30 MB of ffmpeg that nothing here calls. cv2
# loads it lazily from VideoCapture, so every op the art step uses (inpaint,
# medianBlur, dilate, GaussianBlur, cvtColor) works without it - verified before
# this line was added.
PRUNE_SUBSTR = ("opencv_videoio_ffmpeg",)


def fetch_runtime():
    zp = os.path.join(CACHE, "py312.zip")
    if not os.path.isfile(zp) or os.path.getsize(zp) < 5_000_000:
        if not os.path.isdir(CACHE):
            os.makedirs(CACHE)
        sys.stdout.write("downloading the embeddable python runtime ...\n")
        urllib.request.urlretrieve(PY_ZIP_URL, zp + ".part")
        os.replace(zp + ".part", zp)
    with zipfile.ZipFile(zp) as z:
        names = z.namelist()
        assert "python.exe" in names and any(n.endswith("._pth") for n in names), names[:8]
    return zp


def fetch_packages():
    sp = os.path.join(CACHE, "sp")
    if not os.path.isdir(sp):
        os.makedirs(sp)
    missing = [d for d, m in zip(DEPS, MARKERS) if not os.path.isdir(os.path.join(sp, m))]
    if missing:
        sys.stdout.write("installing %s into %s ...\n" % (" ".join(missing), sp))
        p = subprocess.run([sys.executable, "-m", "pip", "install", "--quiet", "--no-warn-script-location",
                            "--no-compile", "--target", sp] + missing, capture_output=True, text=True)
        if p.returncode != 0:
            raise SystemExit("pip failed:\n" + (p.stderr or p.stdout)[-1500:])
        still = [m for m in MARKERS if not os.path.isdir(os.path.join(sp, m))]
        if still:
            raise SystemExit("pip reported success but %s is still missing from %s" % (still, sp))
    return sp


def copy_tree(src, dst):
    if not os.path.isdir(src):
        raise SystemExit("missing: " + src)
    for root, dirs, files in os.walk(src):
        dirs[:] = [d for d in dirs if d not in SKIP_DIRS]
        rel = os.path.relpath(root, src)
        out = os.path.join(dst, rel) if rel != "." else dst
        if not os.path.isdir(out):
            os.makedirs(out)
        for f in files:
            if f.endswith((".pyc", ".pyo")):
                continue
            if any(s in f for s in PRUNE_SUBSTR):
                continue
            shutil.copy2(os.path.join(root, f), os.path.join(out, f))


def build_stage():
    if os.path.isdir(STAGE):
        shutil.rmtree(STAGE)
    os.makedirs(STAGE)
    for f in TOP:
        if not os.path.isfile(os.path.join(REPO, f)):
            raise SystemExit("missing top-level file: " + f)
        shutil.copy2(os.path.join(REPO, f), os.path.join(STAGE, f))
    # cmd.exe reads a batch file line by line and its label/goto handling is not reliable when the
    # file is LF-only; some extractors hand on the bytes exactly as zipped, so the archive itself
    # has to carry CRLF. See audit_payload().
    for f in TOP:
        if f.endswith(".bat"):
            p = os.path.join(STAGE, f)
            with io.open(p, "rb") as fh:
                raw = fh.read()
            with io.open(p, "wb") as fh:
                fh.write(raw.replace(b"\r\n", b"\n").replace(b"\n", b"\r\n"))
    copy_tree(os.path.join(REPO, "data"), os.path.join(STAGE, "data"))
    # README links to docs/CHANGES.md and the tree diagram promises it, so the offline
    # copy of the package has to actually carry it
    copy_tree(os.path.join(REPO, "docs"), os.path.join(STAGE, "docs"))
    copy_tree(os.path.join(REPO, "src", "gh2mod"), os.path.join(STAGE, "src", "gh2mod"))

    app = os.path.join(STAGE, "app")
    os.makedirs(app)
    for name, dst in (("gh2il.exe", "gh2il.exe"), ("GH2EncyTabs.dll", "GH2EncyTabs.dll")):
        src = os.path.join(REPO, "bin", name)
        if not os.path.isfile(src):
            raise SystemExit("build first, %s is missing: %s" % (name, src))
        shutil.copy2(src, os.path.join(app, dst))

    rt = os.path.join(app, "runtime")
    os.makedirs(rt)
    with zipfile.ZipFile(fetch_runtime()) as z:
        z.extractall(rt)
    pth = [f for f in os.listdir(rt) if f.endswith("._pth")]
    assert len(pth) == 1, pth
    with io.open(os.path.join(rt, pth[0]), "w", encoding="utf-8", newline="\r\n") as f:
        f.write(PTH)
    copy_tree(fetch_packages(), os.path.join(rt, "Lib", "site-packages"))
    return rt


def smoke(rt):
    """The shipped interpreter must be able to import both dependencies and our own package."""
    code = ("import sys, UnityPy, numpy, cv2, gh2mod.steps, gh2mod.usheap, gh2mod.artgen;"
            "print(sys.version.split()[0], UnityPy.__version__, numpy.__version__,"
            " cv2.__version__, len(gh2mod.steps.__file__) > 0)")
    p = subprocess.run([os.path.join(rt, "python.exe"), "-c", code], capture_output=True, text=True,
                       encoding="utf-8", errors="replace")
    if p.returncode != 0:
        raise SystemExit("runtime smoke test failed:\n" + (p.stderr or p.stdout)[-1500:])
    return (p.stdout or "").strip()


GAME_EXT = (".unity3d", ".assets", ".ress", ".resm", ".png", ".jpg", ".jpeg", ".tga", ".psd",
            ".ogg", ".mp3", ".wav", ".mp4", ".avi", ".webm", ".shader", ".bundle")
FORBIDDEN_NAME = ("__pycache__", ".pyc", ".log", ".flag", "mod-backup")


def _identity_words():
    """This machine's own identifiers, read from the environment at run time.

    A gate whose job is to keep local detail out of the shipped files must not contain that detail
    itself, or the checker becomes the leak. Escaped, because these strings end up inside a pattern.
    """
    out = set()
    for v in (os.environ.get("USERNAME"), os.environ.get("USER"),
              os.path.basename(os.path.expanduser("~"))):
        v = (v or "").strip()
        if len(v) >= 4 and re.fullmatch(r"[A-Za-z0-9_.\-]+", v):
            out.add(re.escape(v))
    return "|" + ("|".join(sorted(out)) if out else "")


_ID = _identity_words()
SECRET = re.compile((r"github_pat_[0-9A-Za-z_]{16,}|ghp_[0-9A-Za-z]{20,}|-----BEGIN"
                     + _ID.rstrip("|")).encode() if _ID != "|" else
                    re.compile(rb"github_pat_[0-9A-Za-z_]{16,}|ghp_[0-9A-Za-z]{20,}|-----BEGIN"))
# Third-party wheels are exempt: numpy legitimately ships its CI build path in __config__.py, and
# that is the upstream author's machine, not this one.
LOCALPATH = re.compile((r"[A-Za-z]:[\\/]{1,2}(?:Users|Games" + _ID + r")[\\/]|HTTPS_PROXY|http_proxy").encode())
OURS = re.compile(r"GuiltyHell2Mod/(?:src|data|docs)/|GuiltyHell2Mod/[^/]+$")
TEXT_EXT = (".py", ".pyi", ".md", ".txt", ".json", ".bat", "._pth", ".cfg", ".toml", ".cs")
REQUIRED = ("GuiltyHell2Mod/install.bat", "GuiltyHell2Mod/restore.bat", "GuiltyHell2Mod/README.md",
            "GuiltyHell2Mod/LICENSE", "GuiltyHell2Mod/NOTICE", "GuiltyHell2Mod/data/known_good.json",
            "GuiltyHell2Mod/src/gh2mod/__main__.py", "GuiltyHell2Mod/app/gh2il.exe",
            "GuiltyHell2Mod/app/GH2EncyTabs.dll", "GuiltyHell2Mod/app/runtime/python.exe")


def audit_zip(zp):
    """Gate the archive a player actually receives - the staged folder is not the product, and
    make_zip() filters it, so checking the stage would prove nothing about what ships."""
    problems = []
    with zipfile.ZipFile(zp) as z:
        names = z.namelist()
        for want in REQUIRED:
            if want not in names:
                problems.append("missing from the archive: " + want)
        scanned = 0
        for n in names:
            low = n.lower()
            if os.path.splitext(low)[1] in GAME_EXT:
                problems.append("game-shaped file in the package: " + n)
            if any(b in low for b in FORBIDDEN_NAME):
                problems.append("build leftover in the package: " + n)
            if not n.endswith(".bat"):
                continue
            raw = z.read(n)
            if raw.count(b"\n") != raw.count(b"\r\n"):
                problems.append("%s is not fully CRLF - cmd.exe can lose its labels" % n)
        for n in names:
            if not n.endswith(TEXT_EXT) or z.getinfo(n).file_size > 5_000_000:
                continue
            scanned += 1
            blob = z.read(n)
            m = SECRET.search(blob)
            if m:
                problems.append("credential or local identity inside a shipped file: %s -> %r"
                                % (n, m.group(0)[:40]))
            if OURS.search(n):
                m = LOCALPATH.search(blob)
                if m:
                    problems.append("this machine's path inside one of our own files: %s -> %r"
                                    % (n, m.group(0)[:40]))
        dlg = [n for n in names if "/data/dialogue/" in n and n.endswith(".txt")]
        if len(dlg) < 200:
            problems.append("data/dialogue looks short: %d file(s)" % len(dlg))
    if problems:
        raise SystemExit("package audit failed:\n  " + "\n  ".join(problems[:20]))
    return "%d file(s) audited, %d of them content-scanned" % (len(names), scanned)


def make_zip():
    if not os.path.isdir(DIST):
        os.makedirs(DIST)
    out = os.path.join(DIST, "GuiltyHell2Mod.zip")
    if os.path.isfile(out):
        os.remove(out)
    n = 0
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for root, dirs, files in os.walk(STAGE):
            dirs[:] = [d for d in dirs if d not in SKIP_DIRS]
            for f in sorted(files):
                p = os.path.join(root, f)
                z.write(p, os.path.relpath(p, DIST).replace("\\", "/"))
                n += 1
    return out, n


def main():
    rt = build_stage()
    info = smoke(rt)
    zp, count = make_zip()
    audit = audit_zip(zp)
    raw = sum(os.path.getsize(os.path.join(r, f))
              for r, _d, fs in os.walk(STAGE) for f in fs)
    lines = ["runtime ok: " + info,
             "archive audit: " + audit,
             "staged files: %d, %.1f MB raw" % (count, raw / 1048576.0),
             "archive: %s (%.1f MB, sha256 %s)" % (zp, os.path.getsize(zp) / 1048576.0, sha(zp))]
    with io.open(os.path.join(WORK, "_modrepo_build", "_package_report.txt"), "w",
                 encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    print("\n".join(lines).encode(sys.stdout.encoding or "utf-8", "replace")
          .decode(sys.stdout.encoding or "utf-8", "replace"))
    return 0


if __name__ == "__main__":
    sys.exit(main())

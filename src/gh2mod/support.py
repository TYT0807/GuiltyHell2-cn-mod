"""Shared helpers: game discovery, hashing, the backup manifest, and the console.

Every write the installer performs goes through BackupStore, so a fresh install never touches a
file whose previous contents are not already recorded in MOD-backup/manifest.json.
"""
import hashlib
import io
import json
import os
import shutil
import subprocess
import sys
import time

MANIFEST_VERSION = 1
BACKUP_DIRNAME = "MOD-backup"


def sha256_file(path):
    h = hashlib.sha256()
    with io.open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def read_text(path):
    with io.open(path, "rb") as f:
        raw = f.read()
    if raw[:3] == b"\xef\xbb\xbf":
        return raw[3:].decode("utf-8"), "utf-8-bom"
    if raw[:2] in (b"\xff\xfe", b"\xfe\xff"):
        return raw.decode("utf-16"), "utf-16"
    return raw.decode("utf-8"), "utf-8"


def write_text(path, text, encoding):
    raw = text.encode("utf-8")
    if encoding == "utf-8-bom":
        raw = b"\xef\xbb\xbf" + raw
    d = os.path.dirname(path)
    if not os.path.isdir(d):
        os.makedirs(d)
    tmp = path + ".gh2mod-tmp"
    with io.open(tmp, "wb") as f:
        f.write(raw)
    os.replace(tmp, path)


class Log(object):
    def __init__(self, path=None):
        self.fh = io.open(path, "w", encoding="utf-8", newline="\n") if path else None

    def say(self, msg):
        line = msg.encode(sys.stdout.encoding or "utf-8", "replace").decode(sys.stdout.encoding or "utf-8", "replace")
        sys.stdout.write(line + "\n")
        sys.stdout.flush()
        if self.fh:
            self.fh.write(msg + "\n")

    def step(self, name):
        self.say("")
        self.say("== %s" % name)

    def fail(self, msg):
        self.say("  [X] " + msg)

    def ok(self, msg):
        self.say("  [ok] " + msg)


class Game(object):
    """A located game installation."""

    MARKERS = ["GuiltyHell2_alpha.exe", "GuiltyHell2_alpha_Data"]

    def __init__(self, root):
        self.root = os.path.abspath(root)

    @classmethod
    def looks_like_game(cls, root):
        return root and all(os.path.exists(os.path.join(root, m)) for m in cls.MARKERS)

    @property
    def managed(self):
        return os.path.join(self.root, "GuiltyHell2_alpha_Data", "Managed")

    @property
    def data(self):
        return os.path.join(self.root, "GuiltyHell2_alpha_Data")

    def bundle_dirs(self):
        """The game keeps two copies of every bundle; both must end up byte-identical."""
        out = []
        for rel in [("Assets", "StreamingAssets", "GH2Bundles"),
                    ("GuiltyHell2_alpha_Data", "StreamingAssets", "GH2Bundles")]:
            d = os.path.join(self.root, *rel)
            if os.path.isdir(d):
                out.append(d)
        return out

    @property
    def messages_dir(self):
        return os.path.join(self.data, "StreamingAssets", "Files", "Messages", "Chinese_s")

    @property
    def other_languages(self):
        base = os.path.join(self.data, "StreamingAssets", "Files", "Messages")
        return [os.path.join(base, d) for d in ("Japanese", "English") if os.path.isdir(os.path.join(base, d))]

    @property
    def boot_file(self):
        return os.path.join(self.data, "RuntimeInitializeOnLoads.json")

    def rel(self, path):
        return os.path.relpath(path, self.root).replace("\\", "/")


class BackupStore(object):
    """Backup-before-write + one-click restore.

    manifest.json  { rel: {"sha256":..., "size":..., "created": bool} }
    The backup copy is written the first time a file is about to change and never overwritten
    afterwards, so restoring always returns the file as it was before this installer ever ran.
    """

    def __init__(self, game, log):
        self.game = game
        self.log = log
        self.dir = os.path.join(game.root, BACKUP_DIRNAME)
        self.path = os.path.join(self.dir, "manifest.json")
        self.data = {"version": MANIFEST_VERSION, "created": None, "files": {}}
        if os.path.isfile(self.path):
            with io.open(self.path, encoding="utf-8") as f:
                self.data = json.load(f)

    def _key(self, path):
        return self.game.rel(path)

    def _backup_path(self, key):
        return os.path.join(self.dir, "files", key)

    def protect(self, path):
        """Call immediately before modifying `path`."""
        key = self._key(path)
        if key in self.data["files"]:
            return
        if not os.path.isfile(path):
            self.data["files"][key] = {"sha256": None, "size": 0, "absent": True}
        else:
            bp = self._backup_path(key)
            d = os.path.dirname(bp)
            if not os.path.isdir(d):
                os.makedirs(d)
            shutil.copy2(path, bp)
            self.data["files"][key] = {"sha256": sha256_file(path), "size": os.path.getsize(path)}
        if not self.data.get("created"):
            self.data["created"] = time.strftime("%Y-%m-%d %H:%M:%S")
        self.save()

    def record_added(self, path):
        key = self._key(path)
        if key in self.data["files"]:
            return
        self.data["files"][key] = {"sha256": sha256_file(path), "size": os.path.getsize(path), "added": True}
        self.save()

    def save(self):
        d = os.path.dirname(self.path)
        if not os.path.isdir(d):
            os.makedirs(d)
        with io.open(self.path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(self.data, f, ensure_ascii=False, indent=1)

    def restore(self):
        files = self.data.get("files", {})
        if not files:
            self.log.fail("nothing to restore: no backup manifest in %s" % self.dir)
            return 0
        done = removed = 0
        for key, info in sorted(files.items()):
            target = os.path.join(self.game.root, key.replace("/", os.sep))
            if info.get("added"):
                if os.path.isfile(target):
                    os.remove(target)
                    removed += 1
                continue
            if info.get("absent"):
                if os.path.isfile(target):
                    os.remove(target)
                    removed += 1
                continue
            bp = self._backup_path(key)
            if not os.path.isfile(bp):
                self.log.fail("backup copy missing for %s" % key)
                continue
            shutil.copy2(bp, target)
            done += 1
        self.log.ok("restored %d file(s), removed %d added file(s)" % (done, removed))
        return done

    def is_pristine(self, path, expect_sha):
        return os.path.isfile(path) and sha256_file(path) == expect_sha


def pick_folder(title):
    """Ask Windows for a folder. Returns None if the user cancels or no shell is available."""
    ps = ("Add-Type -AssemblyName System.Windows.Forms;"
          "$d = New-Object System.Windows.Forms.FolderBrowserDialog;"
          "$d.Description = '%s';"
          "$d.ShowNewFolderButton = $false;"
          "if ($d.ShowDialog() -eq 'OK') { Write-Output $d.SelectedPath }" % title.replace("'", ""))
    try:
        p = subprocess.run(["powershell", "-NoProfile", "-STA", "-Command", ps],
                           capture_output=True, text=True, timeout=600)
    except Exception:
        return None
    out = (p.stdout or "").strip().strip('"')
    return out or None

"""Shared helpers: game discovery, hashing, the backup manifest, and the console.

Every write the installer performs goes through BackupStore, so a fresh install never touches a
file whose previous contents are not already recorded in MOD-backup/manifest.json.

Two rules the write path is built around:

* a file is either the old bytes or the new bytes, never a fragment (stage + fsync + replace);
* a backup copy is not trusted until its checksum matches the file it came from;
* bytes that are already this MOD's output are never filed away as somebody's original.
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
TMP_PREFIX = "~gh2mod-"
REPLACE_TRIES = 4
REPLACE_PAUSE = 0.4


class WriteAbort(Exception):
    """A staged write could not be completed. The destination still holds its previous bytes."""


def sha256_file(path):
    h = hashlib.sha256()
    with io.open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def _swap(tmp, dst):
    last = None
    for _attempt in range(REPLACE_TRIES):
        try:
            os.replace(tmp, dst)
            return
        except OSError as e:
            last = e
            time.sleep(REPLACE_PAUSE)
    try:
        os.remove(tmp)
    except OSError:
        pass
    raise WriteAbort("替换失败 %s: %s" % (dst, last))


def atomic_copy(src, dst):
    """Copy src onto dst so dst is never left half-written.

    Staged in the destination directory (same volume, so the swap is atomic), fsynced, verified by
    size and checksum, then swapped in with retries for the case where antivirus is still holding
    the target open from the previous write.
    """
    d = os.path.dirname(dst) or "."
    if not os.path.isdir(d):
        os.makedirs(d)
    tmp = os.path.join(d, TMP_PREFIX + os.path.basename(dst) + ".tmp")
    src_size = os.path.getsize(src)
    try:
        with io.open(src, "rb") as fi, io.open(tmp, "wb") as fo:
            shutil.copyfileobj(fi, fo, 1 << 20)
            fo.flush()
            os.fsync(fo.fileno())
        if os.path.getsize(tmp) != src_size:
            raise WriteAbort("暂存大小不符 %s: %d != %d" % (os.path.basename(dst), os.path.getsize(tmp), src_size))
        if sha256_file(tmp) != sha256_file(src):
            raise WriteAbort("暂存校验不符 %s" % os.path.basename(dst))
        shutil.copystat(src, tmp)
        _swap(tmp, dst)
        if os.path.getsize(dst) != src_size:
            raise WriteAbort("换入后大小不符 %s" % dst)
    except OSError as e:
        try:
            if os.path.isfile(tmp):
                os.remove(tmp)
        except OSError:
            pass
        raise WriteAbort("写入失败 %s: %s" % (dst, e))
    return src_size


def sweep_tmp(dirs):
    """Remove staging leftovers from an interrupted earlier run. Returns how many were dropped.

    Only the folders this MOD writes into are searched: a name-prefix match is not a licence to
    walk somebody's whole game tree looking for files to delete.
    """
    gone = 0
    seen = set()
    for top in dirs:
        top = os.path.abspath(top)
        if top in seen or not os.path.isdir(top):
            continue
        seen.add(top)
        for base, _dirs, files in os.walk(top):
            for name in files:
                if name.startswith(TMP_PREFIX) and name.endswith(".tmp"):
                    try:
                        os.remove(os.path.join(base, name))
                        gone += 1
                    except OSError:
                        pass
    return gone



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
    tmp = os.path.join(d, TMP_PREFIX + os.path.basename(path) + ".tmp")
    try:
        with io.open(tmp, "wb") as f:
            f.write(raw)
            f.flush()
            os.fsync(f.fileno())
        if os.path.getsize(tmp) != len(raw):
            raise WriteAbort("暂存大小不符: %s" % path)
        _swap(tmp, path)
    except OSError as e:
        try:
            if os.path.isfile(tmp):
                os.remove(tmp)
        except OSError:
            pass
        raise WriteAbort("写入失败 %s: %s" % (path, e))
    return len(raw)


class Log(object):
    """Mirrors every line to the console and to a log file.

    The log file is a convenience, never a reason to fail: if the intended location is not writable
    (read-only share, extracted zip, a program folder without permission) it falls back to
    %LOCALAPPDATA%, and if even that fails it keeps going with no file at all.
    """

    def __init__(self, path=None):
        self.fh = None
        self.path = None
        self.fell_back = False
        self.quiet = False
        candidates = []
        if path:
            candidates.append(path)
            local = os.environ.get("LOCALAPPDATA") or os.path.expanduser("~")
            candidates.append(os.path.join(local, "GuiltyHell2Mod", "logs", os.path.basename(path)))
        for cand in candidates:
            try:
                d = os.path.dirname(cand)
                if d and not os.path.isdir(d):
                    os.makedirs(d)
                self.fh = io.open(cand, "w", encoding="utf-8", newline="\n")
                self.path = cand
                self.fell_back = cand != candidates[0]
                break
            except OSError:
                continue

    def say(self, msg):
        """`quiet` (set for --json) keeps the human narration in the log file so stdout stays parseable."""
        if not self.quiet:
            line = msg.encode(sys.stdout.encoding or "utf-8", "replace").decode(sys.stdout.encoding or "utf-8", "replace")
            sys.stdout.write(line + "\n")
            sys.stdout.flush()
        if self.fh:
            self.fh.write(msg + "\n")
            self.fh.flush()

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


def load_patched_map(data_dir):
    """basename(lower) -> the sha256 this MOD writes, for every file known_good.json tracks.

    The installer needs it to tell "the player's original" apart from "a previous run of this MOD"
    when MOD-backup is missing; without it, a re-install would archive its own output as the
    pristine copy and make restore a no-op that still reports success.
    """
    p = os.path.join(data_dir, "known_good.json")
    if not os.path.isfile(p):
        return {}
    with io.open(p, encoding="utf-8") as f:
        files = (json.load(f) or {}).get("files") or {}
    return dict((k.lower(), v["patched_sha256"]) for k, v in files.items() if v.get("patched_sha256"))


class BackupStore(object):
    """Backup-before-write + one-click restore.

    manifest.json  { rel: {"sha256":..., "size":..., "created": bool} }
    The backup copy is written the first time a file is about to change and never overwritten
    afterwards, so restoring always returns the file as it was before this installer ever ran.

    An entry may also carry "lost": the file was already this MOD's output when it was first
    touched, so no original exists on this machine and restore must not pretend otherwise.
    """

    def __init__(self, game, log, patched=None):
        self.game = game
        self.log = log
        self.patched = patched or {}
        self.lost = []
        self.unrestored = []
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

    @staticmethod
    def _safe_key(key):
        """A manifest is a plain json file; a hand-edited or corrupted one must not be able to steer
        writes outside the game folder."""
        if not key or os.path.isabs(key) or "\x00" in key:
            return False
        return ".." not in key.replace("\\", "/").split("/")

    def is_patched(self, path):
        """True when this file already holds exactly the bytes a previous run of this MOD wrote."""
        want = self.patched.get(os.path.basename(path).lower())
        return bool(want) and os.path.isfile(path) and sha256_file(path) == want

    def protect(self, path):
        """Call immediately before modifying `path`. Raises WriteAbort if the backup cannot be
        made and verified, so the caller never modifies a file it cannot put back."""
        key = self._key(path)
        if not self._safe_key(key):
            raise WriteAbort("refusing to track a path outside the game folder: %r" % key)
        if key in self.data["files"]:
            return
        if not os.path.isfile(path):
            self.data["files"][key] = {"sha256": None, "size": 0, "absent": True}
        else:
            want = sha256_file(path)
            if self.patched.get(os.path.basename(path).lower()) == want:
                self.data["files"][key] = {"sha256": want, "size": os.path.getsize(path), "lost": True}
                self.lost.append(key)
            else:
                bp = self._backup_path(key)
                atomic_copy(path, bp)
                if sha256_file(bp) != want:
                    raise WriteAbort("备份写入后校验失败: %s" % key)
                self.data["files"][key] = {"sha256": want, "size": os.path.getsize(path)}
        if not self.data.get("created"):
            self.data["created"] = time.strftime("%Y-%m-%d %H:%M:%S")
        self.save()

    def snapshot(self):
        """Keys already tracked before this run; rollback() only undoes what appears after it."""
        return set(self.data["files"])

    def rollback(self, baseline):
        """Undo only the entries this run added, newest first. Anything an earlier run left alone is
        not touched, so a failed reinstall cannot destroy a good backup."""
        fresh = [k for k in self.data["files"] if k not in baseline]
        undone = 0
        for key in sorted(fresh, reverse=True):
            if not self._safe_key(key):
                continue
            info = self.data["files"][key]
            if info.get("lost"):
                continue
            target = os.path.join(self.game.root, key.replace("/", os.sep))
            try:
                if info.get("added") or info.get("absent"):
                    if os.path.isfile(target):
                        os.remove(target)
                        undone += 1
                else:
                    bp = self._backup_path(key)
                    if os.path.isfile(bp):
                        atomic_copy(bp, target)
                        undone += 1
            except (OSError, WriteAbort) as e:
                self.log.fail("回滚 %s 失败: %s" % (key, e))
            self.data["files"].pop(key, None)
        self.save()
        return undone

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
        tmp = self.path + ".tmp"
        with io.open(tmp, "w", encoding="utf-8", newline="\n") as f:
            json.dump(self.data, f, ensure_ascii=False, indent=1)
            f.flush()
            os.fsync(f.fileno())
        os.replace(tmp, self.path)

    def restore(self):
        files = self.data.get("files", {})
        if not files:
            self.log.fail("nothing to restore: no backup manifest in %s" % self.dir)
            return 0
        done = removed = refused = lost = 0
        for key, info in sorted(files.items(), reverse=True):
            if not self._safe_key(key):
                self.log.fail("manifest 里有不正常的路径，跳过: %r" % key)
                refused += 1
                continue
            target = os.path.join(self.game.root, key.replace("/", os.sep))
            if info.get("lost"):
                lost += 1
                continue
            if info.get("added") or info.get("absent"):
                if os.path.isfile(target):
                    try:
                        os.remove(target)
                        removed += 1
                    except OSError as e:
                        self.log.fail("删除 %s 失败: %s" % (key, e))
                continue
            bp = self._backup_path(key)
            if not os.path.isfile(bp):
                self.log.fail("backup copy missing for %s" % key)
                continue
            if info.get("sha256") and sha256_file(bp) != info["sha256"]:
                self.log.fail("备份本身已损坏（校验不符），不写回: %s" % key)
                refused += 1
                continue
            try:
                atomic_copy(bp, target)
                done += 1
            except WriteAbort as e:
                self.log.fail("还原 %s 失败: %s" % (key, e))
        self.log.ok("restored %d file(s), removed %d added file(s)%s"
                    % (done, removed, (", %d refused" % refused) if refused else ""))
        self.unrestored = sorted(k for k, v in files.items() if v.get("lost"))
        if self.unrestored:
            self.log.say("  [!] 另有 %d 个文件在这台机器上没有原版可还原：安装前它们就已经是本 MOD 的成品，"
                         "MOD-backup 里从没留过它们的备份（多半是那个文件夹被删过）。它们会停在补丁后的状态，"
                         "要回到日文原版请用作者的原始安装包重装游戏本体。" % len(self.unrestored))
            for key in self.unrestored[:5]:
                self.log.say("      - " + key)
        return done + removed + lost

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

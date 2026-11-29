r"""Find the game folder on someone else's PC, without asking them to know where it is.

Why this module exists: the installer is run by people who bought the game on Booth/DLSite and
dropped it wherever they felt like, and the folder picker only works if they remember where. But a
"search every file on every drive" walk is exactly the thing that makes a machine unresponsive, so
every source here is bounded:

  * the uninstall registry keys the game's own installer writes;
  * Steam's own library list (we read the file it maintains instead of scanning);
  * a depth-limited, name-filtered scandir sweep with a wall-clock budget, only when the first two
    found nothing, and never through reparse points (a junction would loop us back to the root).

Nothing here writes a file, opens a network connection, or sends anything anywhere. `probe()` is
read-only and never raises: a half-detected game must still produce a report, because that report is
what the user reads before deciding to install.
"""
import collections
import io
import json
import os
import re
import time

from . import guards
from .support import BACKUP_DIRNAME, Game, sha256_file

EXE = "GuiltyHell2_alpha.exe"
TITLE_HINTS = ("guiltyhell", "guilty hell", "ギルティヘル")

SCAN_DEPTH = 4
SCAN_BUDGET = 12.0          # seconds, all drives together
SCAN_MAX_ENTRIES = 4000     # entries read in one directory, so a huge tree can't eat the whole budget
SCAN_SKIP = {"windows", "$recycle.bin", "system volume information", "programdata", "appdata",
             "users", "documents and settings", "recovery", "perflogs", "microsoft", "intel",
             "amd", "nvidia", "dfsgs", "onedrivercache", "windowsapps", "perfmon"}


def _looks_like_title(name):
    return any(h in name.lower() for h in TITLE_HINTS)


def _fixed_drives():
    out = []
    for i in range(26):
        letter = chr(ord("A") + i) + ":\\"
        if not os.path.isdir(letter):
            continue
        try:
            if guards.drive_kind(letter) in ("local", "ram"):
                out.append(letter)
        except Exception:
            pass
    return out


def _qsub(key, name):
    import winreg
    try:
        val, _ = winreg.QueryValueEx(key, name)
        return val if isinstance(val, str) and val else None
    except OSError:
        return None


def _from_registry():
    """The game's own installer records where it put itself; we only read what it wrote."""
    try:
        import winreg
    except ImportError:
        return []
    found = []
    hive_flag = ((winreg.HKEY_LOCAL_MACHINE, winreg.KEY_WOW64_32KEY),
                 (winreg.HKEY_LOCAL_MACHINE, winreg.KEY_WOW64_64KEY),
                 (winreg.HKEY_CURRENT_USER, None))
    for hive, flag in hive_flag:
        access = winreg.KEY_READ | (flag if flag is not None else winreg.KEY_WOW64_64KEY)
        try:
            key = winreg.OpenKey(hive, r"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", 0, access)
        except OSError:
            continue
        try:
            names = [winreg.EnumKey(key, i) for i in range(winreg.QueryInfoKey(key)[0])]
        except OSError:
            winreg.CloseKey(key)
            continue
        for sub_name in names:
            try:
                sub = winreg.OpenKey(key, sub_name, 0, access)
            except OSError:
                continue
            try:
                display = _qsub(sub, "DisplayName") or ""
                loc = _qsub(sub, "InstallLocation")
            finally:
                winreg.CloseKey(sub)
            if loc and _looks_like_title(display) and os.path.isfile(os.path.join(loc, EXE)):
                found.append(loc)
        winreg.CloseKey(key)
    return found


def _steam_libraries():
    steam = None
    try:
        import winreg
        for hive in (winreg.HKEY_CURRENT_USER, winreg.HKEY_LOCAL_MACHINE):
            try:
                k = winreg.OpenKey(hive, r"Software\Valve\Steam")
            except OSError:
                continue
            try:
                steam = _qsub(k, "SteamPath") or _qsub(k, "InstallPath")
            finally:
                winreg.CloseKey(k)
            if steam:
                break
    except ImportError:
        pass
    if not steam:
        for cand in (os.path.expandvars(r"%ProgramFiles(x86)%\Steam"),
                     os.path.expandvars(r"%ProgramFiles%\Steam")):
            if cand and os.path.isdir(cand):
                steam = cand
                break
    libs = []
    if steam:
        libs.append(steam)
        for rel in (("steamapps", "libraryfolders.vdf"), ("config", "libraryfolders.vdf")):
            vdf = os.path.join(steam, *rel)
            if not os.path.isfile(vdf):
                continue
            try:
                text = io.open(vdf, encoding="utf-8", errors="replace").read()
            except OSError:
                continue
            for m in re.finditer(r'"path"\s+"([^"]+)"', text):
                p = m.group(1).replace("\\\\", "\\")
                if os.path.isdir(p) and p not in libs:
                    libs.append(p)
            break
    return libs


def _from_steam():
    out = []
    for lib in _steam_libraries():
        common = os.path.join(lib, "steamapps", "common")
        try:
            for e in os.scandir(common):
                if e.is_dir(follow_symlinks=False) and os.path.isfile(os.path.join(e.path, EXE)):
                    out.append(e.path)
        except OSError:
            continue
    return out


def _is_reparse(entry):
    try:
        st = entry.stat(follow_symlinks=False)
    except OSError:
        return True
    return bool(getattr(st, "st_file_attributes", 0) & 0x400)      # FILE_ATTRIBUTE_REPARSE_POINT


def _sweep(deadline):
    """Opt-in sweep for the folder a player put the game in themselves.

    Breadth-first, so a shallow install is found before the budget runs out on some deep tree, and
    unfiltered below the skip list: guessing which folder names a person uses is both unreliable and
    none of our business. `Users` is on the skip list, so a home tree is never walked into.
    """
    hits = []
    for drive in _fixed_drives():
        queue = collections.deque([(drive, 0)])
        while queue:
            if time.time() > deadline:
                return hits
            path, depth = queue.popleft()
            try:
                it = os.scandir(path)
            except OSError:
                continue
            with it:
                for seen, e in enumerate(it):
                    if seen >= SCAN_MAX_ENTRIES or time.time() > deadline:
                        return hits
                    try:
                        if not e.is_dir(follow_symlinks=False) or e.is_symlink() or _is_reparse(e):
                            continue
                    except OSError:
                        continue
                    name = e.name
                    low = name.lower()
                    if low in SCAN_SKIP or name.startswith((".", "$", "~")):
                        continue
                    if os.path.isfile(os.path.join(e.path, EXE)):
                        hits.append(e.path)
                    elif depth < SCAN_DEPTH:
                        queue.append((e.path, depth + 1))
    return hits


def candidates(extra=None):
    """Plausible game roots, most reliable source first. Cheap sources only."""
    raw = list(extra or [])
    env = os.environ.get("GH2MOD_DIR")
    if env:
        raw.append(env)
    raw.append(os.getcwd())
    for fn in (_from_registry, _from_steam):
        try:
            raw.extend(fn())
        except Exception:
            pass
    return _uniq(raw)


def deep_candidates():
    """The sweep. Only called when candidates() came up empty."""
    try:
        return _uniq(_sweep(time.time() + SCAN_BUDGET))
    except Exception:
        return []


def _uniq(paths):
    out, seen = [], set()
    for p in paths:
        try:
            c = os.path.normpath(os.path.abspath(p))
        except (OSError, ValueError):
            continue
        if c.lower() in seen or not Game.looks_like_game(c):
            continue
        seen.add(c.lower())
        out.append(c)
    return out


def probe(root, gate=None):
    """Read-only description of what installing into this folder would do."""
    info = {"root": os.path.normpath(os.path.abspath(root)), "ok": False, "notes": []}
    try:
        if not os.path.isfile(os.path.join(info["root"], EXE)):
            info["notes"].append("这里没有 %s，不是游戏根目录" % EXE)
            return info
        info["ok"] = True
        game = Game(info["root"])
        dll = os.path.join(game.managed, "Assembly-CSharp.dll")
        info["managed"] = os.path.isfile(dll)
        if info["managed"]:
            cur = sha256_file(dll)
            info["dll_sha256"] = cur
            g = (gate or {}).get("Assembly-CSharp.dll") or {}
            info["dll_state"] = ("pristine" if cur == g.get("pristine_sha256") else
                                 "patched" if cur == g.get("patched_sha256") else
                                 "foreign" if g else "unknown")
        names = set()
        for d in game.bundle_dirs():
            names |= set(n for n in _names(d) if n.startswith("chinese_s_") and "." not in n)
        info["bundles"] = len(names)
        man = os.path.join(game.root, BACKUP_DIRNAME, "manifest.json")
        if os.path.isfile(man):
            try:
                info["backup_rows"] = len(json.load(io.open(man, encoding="utf-8")).get("files", {}))
            except Exception:
                info["backup_rows"] = -1
        procs = sorted(set(guards.running_game()))
        if procs:
            info["running"] = procs
            info["notes"].append("游戏正在运行（%s），要先完全退出才能装" % ", ".join(procs))
        free = guards.free_bytes(game.root)
        info["free_mb"] = (free // (1 << 20)) if free else None
        writable, why = guards.dir_writable(game.root)
        info["writable"] = writable
        if not writable:
            info["notes"].append("这个目录写不进去：%s" % why)
        info["notes"].extend(guards.suspicious_location(game.root))
    except Exception as e:
        info["notes"].append("检测这个文件夹时出错：%s" % e)
    return info


def _names(d):
    """Bundle entries are files (chinese_s_story is one file, not a folder), so list everything."""
    try:
        return [e.name for e in os.scandir(d)]
    except OSError:
        return []


STATE_ZH = {"pristine": "原版，没装过本 MOD", "patched": "已装本 MOD",
            "foreign": "程序集被其他改动动过", "unknown": "版本未知"}


def describe(info):
    if not info.get("ok"):
        return "%s  <- 不是游戏目录" % info["root"]
    bits = [info["root"],
            "程序集: " + STATE_ZH.get(info.get("dll_state"), "-"),
            "文本表: %d 张" % info.get("bundles", 0)]
    if info.get("backup_rows", 0) > 0:
        bits.append("已有备份 %d 项" % info["backup_rows"])
    if info.get("free_mb") is not None:
        bits.append("剩余 %d MB" % info["free_mb"])
    if info.get("writable") is False:
        bits.append("不可写")
    return " | ".join(bits)

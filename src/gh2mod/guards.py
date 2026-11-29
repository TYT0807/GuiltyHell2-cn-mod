"""Pre-flight safety probes: no target file is modified, and no game content is rewritten.

The only thing written is the throwaway `~gh2mod-probe.tmp` used to prove a folder really accepts
files (ACLs, read-only shares and the protected-folder prompt show up there and nowhere else).

The point is that the installer should fail *before* it has modified anything, with a sentence the
player can act on, rather than failing halfway through a 6 MB dll overwrite.
"""
import ctypes
import io
import json
import os
import shutil
import subprocess
import sys
import time

GAME_EXES = ("guiltyhell2_alpha.exe", "guiltyhell2.exe")
MARGIN = 1.25
MIN_FREE = 300 << 20
MIN_TMP_FREE = 150 << 20

GENERIC_WRITE = 0x40000000
OPEN_EXISTING = 3
FILE_SHARE_READ = 0x00000001
INVALID = ctypes.c_void_p(-1).value

_DRIVE_LABELS = {0: "unknown", 1: "no-root", 2: "removable", 3: "local", 4: "network", 5: "optical", 6: "ram"}

if os.name == "nt":
    # use_last_error is required: ctypes.GetLastError() returns the C runtime errno, not the Win32
    # one, which would make every branch below report the wrong reason.
    _K32 = ctypes.WinDLL("kernel32", use_last_error=True)
    _K32.CreateFileW.restype = ctypes.c_void_p
    _K32.CreateFileW.argtypes = [ctypes.c_wchar_p, ctypes.c_uint32, ctypes.c_uint32, ctypes.c_void_p,
                                 ctypes.c_uint32, ctypes.c_uint32, ctypes.c_void_p]
    _K32.GetDriveTypeW.argtypes = [ctypes.c_wchar_p]


def write_probe(path):
    """(ok, reason) for "could we take write access to this file right now"."""
    if not os.path.isfile(path):
        return True, ""
    if os.name != "nt":
        try:
            with open(path, "r+b"):
                return True, ""
        except OSError as e:
            return False, str(e)
    h = _K32.CreateFileW(path, GENERIC_WRITE, FILE_SHARE_READ, None, OPEN_EXISTING, 0, None)
    if h not in (None, INVALID):
        _K32.CloseHandle(ctypes.c_void_p(h))
        return True, ""
    err = ctypes.get_last_error()
    if err == 32:
        return False, "被其他程序占用（游戏还开着？）"
    if err == 5:
        return False, "没有写权限（只读属性、受保护目录或磁盘权限）"
    if err == 19:
        return False, "介质是写保护的"
    return False, "winerror %d" % err


def dir_writable(d):
    """Probe a directory by really writing and removing a file — read-only shares, ACLs and the UAC
    prompt for protected folders all show up here and nowhere else."""
    if not os.path.isdir(d):
        try:
            os.makedirs(d)
        except OSError as e:
            return False, "建不出来: %s" % e
    probe = os.path.join(d, "~gh2mod-probe.tmp")
    try:
        with open(probe, "wb") as f:
            f.write(b"0" * (1 << 16))
            f.flush()
            os.fsync(f.fileno())
        os.remove(probe)
        return True, ""
    except OSError as e:
        try:
            os.remove(probe)
        except OSError:
            pass
        return False, str(e)


def free_bytes(path):
    d = os.path.abspath(path)
    while d and not os.path.isdir(d):
        parent = os.path.dirname(d)
        if parent == d:
            break
        d = parent
    try:
        return shutil.disk_usage(d).free
    except OSError:
        return None


def drive_kind(path):
    if os.name != "nt":
        return "local"
    if path.startswith("\\\\"):
        return "network"
    root = os.path.splitdrive(os.path.abspath(path))[0]
    if not root:
        return "local"
    try:
        return _DRIVE_LABELS.get(_K32.GetDriveTypeW(root + "\\"), "local")
    except Exception:
        return "local"


def running_game():
    """Process names that look like this game running right now."""
    try:
        p = subprocess.run(["tasklist", "/fo", "csv", "/nh"], capture_output=True, text=True,
                           encoding="utf-8", errors="replace", timeout=25)
    except Exception:
        return []
    hits = []
    for line in (p.stdout or "").splitlines():
        first = line.split('","')[0].strip('"').lower()
        if first in GAME_EXES:
            hits.append(first)
    return hits


def suspicious_location(root):
    """Not wrong, but fails in ways the player would blame on us."""
    low = root.replace("/", "\\").lower()
    out = []
    if "onedrive" in low or "\\dropbox\\" in low or "\\google drive\\" in low:
        out.append("游戏目录在云盘同步路径里。如果文件是「按需下载」状态，安装器读到的是占位符而不是内容；"
                   "请先在云盘里选「始终保留在本机」再装。")
    if low.startswith("c:\\program files"):
        out.append("游戏装在受保护的系统目录里，可能要以管理员身份运行 install.bat。")
    if len(root) > 240:
        out.append("路径很长（%d 字符），深层子目录可能撞上 Windows 传统 260 字符路径上限。" % len(root))
    return out


def _table_names(data_dir):
    d = os.path.join(data_dir, "tables")
    if not os.path.isdir(d):
        return []
    return [n[:-5] for n in sorted(os.listdir(d)) if n.endswith(".json")]


def _art_names(data_dir):
    """[(dir, png)] for the images step_art would generate.

    Read out of the recipes rather than hardcoded, so the preflight count cannot drift
    away from what the install really writes."""
    out = []
    for fname, key, folder in (("baked.json", "asset", "_tex_cn"), ("help.json", "sprite", "_help_cn")):
        p = os.path.join(data_dir, "art", fname)
        if not os.path.isfile(p):
            continue
        try:
            with io.open(p, encoding="utf-8-sig") as f:
                rows = json.load(f)
        except (OSError, ValueError):
            continue
        for d in rows if isinstance(rows, list) else []:
            name = d.get(key)
            if name:
                out.append((folder, name + ".png"))
    return out


def plan_targets(game, data_dir):
    """(modify, add, dirs): files that exist and would be overwritten, files that would be created,
    and directories that must accept new files."""
    modify, add, dirs = [], [], []
    dll = os.path.join(game.managed, "Assembly-CSharp.dll")
    if os.path.isfile(dll):
        modify.append(dll)
    add.append(os.path.join(game.managed, "GH2EncyTabs.dll"))
    boot = game.boot_file
    if os.path.isfile(boot):
        modify.append(boot)
    tables = _table_names(data_dir)
    for d in game.bundle_dirs():
        dirs.append(d)
        for t in tables:
            p = os.path.join(d, "chinese_s_" + t)
            if os.path.isfile(p):
                modify.append(p)
    if os.path.isdir(game.messages_dir):
        dirs.append(game.messages_dir)
        src = os.path.join(data_dir, "dialogue")
        if os.path.isdir(src):
            for name in sorted(os.listdir(src)):
                if not name.endswith(".txt"):
                    continue
                p = os.path.join(game.messages_dir, name)
                (modify if os.path.isfile(p) else add).append(p)
    art = _art_names(data_dir)
    if art:
        add += [os.path.join(game.root, folder, name) for folder, name in art]
        dirs += [os.path.join(game.root, f) for f in sorted({folder for folder, _ in art})]
    return modify, add, dirs


def art_readiness(data_dir):
    """Warn, never fail: the repainted bitmaps are the least essential layer, and both
    the recipe folder and the image libraries can be absent without breaking the text."""
    if not os.path.isdir(os.path.join(data_dir, "art")):
        return ["这个安装包里没有 data/art/，图里烤死的文字不会处理（对白、文本表、界面照装）。"]
    try:
        import numpy  # noqa: F401
        import cv2  # noqa: F401
    except Exception as e:
        return ["内嵌运行时缺少 numpy/opencv（%s），图内文字重绘会跳过，游戏保留原图。" % e]
    return []


def estimate_bytes(modify):
    total = 0
    for p in modify:
        try:
            total += os.path.getsize(p)
        except OSError:
            pass
    return int((total * 2 + (64 << 20)) * MARGIN)


def stranded_targets(game, store, modify):
    """Targets that already carry this MOD's own output while MOD-backup holds no original for them.

    Filing those bytes away as "the original" would turn restore into a no-op that still prints a
    success line, so they are named to the player before anything is written.
    """
    tracked = store.data.get("files", {})
    return [game.rel(p) for p in modify if game.rel(p) not in tracked and store.is_patched(p)]


def orphan_install(game, store):
    """This MOD's fingerprints on the tree with no manifest behind them.

    Either `MOD-backup\\` was deleted or the game came to this machine already patched. Nothing is
    fatal - the point is to say so before writing, since from here on restore can only undo this run.
    """
    if store.data.get("files"):
        return False
    if os.path.isfile(os.path.join(game.managed, "GH2EncyTabs.dll")):
        return True
    boot = game.boot_file
    if not os.path.isfile(boot):
        return False
    from . import steps
    with io.open(boot, "rb") as f:
        return steps.boot_registers_helper(f.read().decode("utf-8-sig", "replace"))


def preflight(game, data_dir, store, log):
    """Returns (fatal, warn). A non-empty `fatal` means: write nothing, explain, exit."""
    started = time.time()
    fatal, warn = [], []

    procs = running_game()
    if procs:
        fatal.append("检测到游戏进程还在运行（%s）。请先完全退出游戏再安装。" % ", ".join(sorted(set(procs))))

    kind = drive_kind(game.root)
    if kind == "removable":
        fatal.append("游戏目录在可移动介质上（%s），就地修改不安全，请把游戏放到本机硬盘。" % game.root)
    elif kind == "optical":
        fatal.append("游戏目录在光盘上，无法写入。")
    elif kind == "network":
        warn.append("游戏目录在网络位置（%s）：断线或共享权限变化会把安装卡在中间，建议先拷到本机盘。" % game.root)

    ok, why = dir_writable(game.root)
    if not ok:
        fatal.append("游戏目录不可写：%s（%s）" % (game.root, why))
    else:
        sweep_target = store.dir if os.path.isdir(store.dir) else game.root
        ok2, why2 = dir_writable(sweep_target)
        if not ok2:
            fatal.append("备份目录建不出来/不可写：%s（%s）" % (sweep_target, why2))

    modify, add, _dirs = plan_targets(game, data_dir)
    if not modify:
        fatal.append("在这个文件夹里没找到任何可识别的目标（Assembly-CSharp.dll / chinese_s_* / "
                     "Messages/Chinese_s 都没有）。这大概不是游戏根目录，或者版本差别太大。")

    stranded = stranded_targets(game, store, modify)
    if stranded:
        warn.append("有 %d 个待改文件现在就已经是本 MOD 的成品，而 MOD-backup 里没有它们的原版（通常是这个文件夹的 "
                    "MOD-backup 被删过，或这份游戏本来就是别人改好的）：%s。安装照旧进行，但这几个文件还原时回不到"
                    "日文原版；要回到原版请用作者的原始安装包重装本体。"
                    % (len(stranded), ", ".join(stranded[:4]) + ("…" if len(stranded) > 4 else "")))

    if orphan_install(game, store):
        warn.append("这份游戏带着本 MOD 装过的痕迹（Managed 里有 GH2EncyTabs.dll，或者启动列表已经注册了它），"
                    "但 MOD-backup\\ 已经不在了：这一版之前的改动在这台机器上无从还原，剧本文件的原文我们也不"
                    "分发。继续安装不会出错，只是 restore.bat 只能回到这次安装之前。")

    locked = 0
    for p in modify:
        ok, why = write_probe(p)
        if not ok:
            locked += 1
            if locked <= 3:
                fatal.append("这个文件现在写不了：%s —— %s" % (game.rel(p), why))
    if locked > 3:
        fatal.append("另外还有 %d 个文件同样被占用或没有写权限。" % (locked - 3))

    need = estimate_bytes(modify)
    free = free_bytes(game.root)
    if free is not None and free < max(need, MIN_FREE):
        fatal.append("磁盘空间不足：预计需要约 %.0f MB，%s 只剩 %.0f MB。"
                     % (need / 1048576.0, game.root, free / 1048576.0))
    tmp_free = free_bytes(os.environ.get("TEMP") or os.path.expanduser("~"))
    if tmp_free is not None and tmp_free < MIN_TMP_FREE:
        fatal.append("临时目录所在磁盘只剩 %.0f MB（需要至少 %.0f MB 放校验副本），请清理后重试。"
                     % (tmp_free / 1048576.0, MIN_TMP_FREE / 1048576.0))

    warn.extend(suspicious_location(game.root))
    warn.extend(art_readiness(data_dir))
    if os.name == "nt":
        try:
            if sys.getwindowsversion().major < 10:
                warn.append("Windows 版本早于 10，内嵌运行时可能启动不了。")
        except Exception:
            pass

    log.say("预检: %d 个待写文件（改 %d / 新增 %d）/ 预计占用 %.0f MB / 磁盘剩余 %s / 用时 %.1fs"
            % (len(modify) + len(add), len(modify), len(add), need / 1048576.0,
               ("%.0f MB" % (free / 1048576.0)) if free else "未知", time.time() - started))
    return fatal, warn

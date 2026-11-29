"""Command line entry point.

  gh2mod install            pick (or pass) the game folder and apply every step
  gh2mod restore            put the backed-up originals back
  gh2mod status             report what this copy of the game currently looks like
  gh2mod detect [--json]    list the game folders we can find, and what state each is in
  gh2mod install --dir X    non-interactive
"""
import argparse
import io
import json
import os
import sys

from .support import (BACKUP_DIRNAME, BackupStore, Game, Log, WriteAbort, load_patched_map,
                      pick_folder, sha256_file, sweep_tmp)
from . import detect, guards, steps

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))


def _clean(path):
    """A Windows path handed over a command line often carries a trailing backslash, and
    "...\\" makes the C runtime swallow the quote. Strip both before trusting it."""
    return os.path.abspath(path.rstrip().rstrip('"').rstrip("\\/"))


def find_home(argv_home):
    if argv_home:
        return _clean(argv_home)
    return os.path.dirname(os.path.dirname(HERE))  # installed layout: app/gh2mod -> repo root


def _read_line(log, prompt):
    """Read a choice from the console. None means "no console to read from"."""
    try:
        if not sys.stdin or not sys.stdin.isatty():
            return None
    except Exception:
        return None
    try:
        return input(prompt)
    except (EOFError, KeyboardInterrupt, OSError):
        return None


def _confirm(log, info):
    log.say("")
    log.say("  目标: %s" % info["root"])
    log.say("  会先备份到: %s" % os.path.join(info["root"], BACKUP_DIRNAME))
    log.say("  改动内容: 剧本对白、文本表、程序内标签与图鉴/小地图修复；另外用你自己游戏里的原图现场重绘 22 张带字图片。存档不动。")
    ans = _read_line(log, "确认对上面这个目录开始安装？输入 y 开始，其他任意输入取消 [y/N] > ")
    return (ans or "").strip().lower() in ("y", "yes", "是")


def _pick_dialog(log, gate, need_confirm):
    log.say("请选择游戏所在的文件夹（就是能看到 GuiltyHell2_alpha.exe 的那一层）")
    for _attempt in range(3):
        chosen = pick_folder("选择 GuiltyHell2 游戏文件夹")
        if not chosen:
            log.say("没有选择文件夹，已取消。")
            return None
        info = detect.probe(chosen, gate)
        if info.get("ok"):
            if need_confirm and not _confirm(log, info):
                log.say("已取消，没有改动任何文件。")
                return None
            return Game(info["root"])
        log.fail("这个文件夹看起来不是游戏目录，请重新选择（要选到 %s 这一层）" % "GuiltyHell2_alpha.exe")
    return None


def _wizard(log, gate, need_confirm):
    """Ask which copy of the game to patch, starting from what we can detect ourselves."""
    found = [detect.probe(p, gate) for p in detect.candidates()]
    for _round in range(8):
        if found:
            log.say("自动找到了这些游戏目录：")
            for i, info in enumerate(found, 1):
                log.say("  [%d] %s" % (i, detect.describe(info)))
                for note in info.get("notes", []):
                    log.say("      - " + note)
        else:
            log.say("没能自动找到游戏目录。")
        ans = _read_line(log, "\n选哪个？输入序号，或 b=浏览文件夹，d=扫一遍硬盘，q=退出 > ")
        if ans is None:                       # started without a console: fall back to the dialog
            return _pick_dialog(log, gate, need_confirm)
        ans = ans.strip().strip('"')
        low = ans.lower()
        if low in ("q", "quit", "exit", ""):
            if low == "":
                log.say("没有输入，已取消。")
            return None
        if low == "b":
            return _pick_dialog(log, gate, need_confirm)
        if low == "d":
            log.say("正在扫本机硬盘（最多 %d 层目录，约 %d 秒，只读）……"
                    % (detect.SCAN_DEPTH, int(detect.SCAN_BUDGET)))
            known = set(f["root"].lower() for f in found)
            found += [p for p in (detect.probe(c, gate) for c in detect.deep_candidates())
                      if p["root"].lower() not in known]
            continue
        if ans and os.path.isdir(_clean(ans)):
            info = detect.probe(ans, gate)
            if info.get("ok"):
                found = [i for i in found if i["root"].lower() != info["root"].lower()] + [info]
                idx = len(found)
            else:
                log.fail("这个目录里没有 %s。" % "GuiltyHell2_alpha.exe")
                continue
        elif low.isdigit():
            idx = int(low)
        else:
            log.say("没看懂。请输入列表里的序号，或 b / d / q。")
            continue
        if not 1 <= idx <= len(found):
            log.say("没有第 %d 项，请重新输入。" % idx)
            continue
        info = found[idx - 1]
        if not info.get("ok"):
            log.say("这一项不是游戏根目录，请换一个。")
            continue
        for note in info.get("notes", []):
            log.say("  [!] " + note)
        if need_confirm and not _confirm(log, info):
            log.say("已取消，没有改动任何文件。")
            return None
        return Game(info["root"])
    log.say("尝试次数太多，已取消。")
    return None


def locate_game(log, explicit, need_confirm=False, gate=None):
    if explicit:
        root = _clean(explicit)
        if Game.looks_like_game(root):
            return Game(root)
        log.fail("that folder is not the game root (no GuiltyHell2_alpha.exe): %s" % root)
        return None
    env = os.environ.get("GH2MOD_DIR")
    if env and Game.looks_like_game(_clean(env)):
        return Game(_clean(env))
    return _wizard(log, gate or {}, need_confirm)


def load_gate(data_dir):
    p = os.path.join(data_dir, "known_good.json")
    if not os.path.isfile(p):
        return {}
    with io.open(p, encoding="utf-8") as f:
        return json.load(f)


def gate_index(gate):
    out = {"bundles": {}}
    for name, info in (gate.get("files") or {}).items():
        if name.startswith("chinese_s_"):
            out["bundles"][name] = info
        else:
            out[name] = info
    return out


def cmd_install(args, log, data_dir, app_dir):
    gate = gate_index(load_gate(data_dir))
    game = locate_game(log, args.dir, need_confirm=True, gate=gate)
    if not game:
        return 2
    log.say("游戏目录: %s" % game.root)
    store = BackupStore(game, log, patched=load_patched_map(data_dir))

    log.step("预检 preflight")
    fatal, warn = guards.preflight(game, data_dir, store, log)
    for w in warn:
        log.say("  [!] " + w)
    if fatal:
        for f in fatal:
            log.fail(f)
        log.say("")
        log.say("没有改动任何文件。把上面的问题解决掉再重新运行 install.bat。")
        return 2
    log.ok("预检通过")

    stale = sweep_tmp(guards.plan_targets(game, data_dir)[2])
    if stale:
        log.say("清理了上次中断留下的 %d 个临时文件" % stale)
    if store.data.get("files"):
        log.say("备份清单已存在（%d 个文件），原始副本不会被覆盖" % len(store.data["files"]))

    baseline = store.snapshot()
    plan = [
        ("剧本对白 Messages/Chinese_s", steps.step_dialogue),
        ("数据库文本表 chinese_s_*", steps.step_bundles),
        ("程序内标签 + 图鉴/页签/小地图修复", lambda *a: steps.step_assembly(*a, app_dir=app_dir)),
        ("图里烤死的文字与帮助插图（现场重绘）", steps.step_art),
    ]
    done = 0
    for title, fn in plan:
        log.step(title)
        try:
            n = fn(game, data_dir, store, log, gate)
            done += 1 if n else 0
        except (steps.Abort, WriteAbort) as e:
            log.fail(str(e))
            _bail_out(game, store, baseline, log)
            return 1
        except Exception as e:
            log.fail("%s: %s" % (type(e).__name__, e))
            _bail_out(game, store, baseline, log)
            return 1
    log.step("完成 ALL DONE")
    log.say("改动 %d 项。启动游戏后在设置里把语言切换为 中文(简体) 即可。" % done)
    log.say("备份保存在: %s" % os.path.join(game.root, "MOD-backup"))
    if store.lost:
        log.say("注意: %d 个文件在安装前就已经是本 MOD 的成品，本机没有它们的原版备份；"
                "restore 时这些文件会停在补丁后的状态（清单里标成 lost）。" % len(store.lost))
    return 0


def _bail_out(game, store, baseline, log):
    """Undo only what this run touched, so a failed install never leaves the game half-patched."""
    fresh = [k for k in store.data["files"] if k not in baseline]
    if not fresh:
        log.say("")
        log.say("本次运行还没有改动任何文件，无需回滚。")
        return
    log.say("")
    log.say("本次已触碰 %d 个文件，正在自动还原……" % len(fresh))
    try:
        n = store.rollback(baseline)
        log.ok("已还原 %d 个文件，游戏回到安装前的状态（存档没有被动过）" % n)
    except Exception as e:
        log.fail("自动还原失败: %s" % e)
        log.say("请手动双击 restore.bat；它会把 %s 里的备份原样写回。" % os.path.join(game.root, "MOD-backup"))
    steps.prune_art_dirs(game, log)


def cmd_restore(args, log, data_dir, app_dir):
    game = locate_game(log, args.dir)
    if not game:
        return 2
    store = BackupStore(game, log)
    log.step("还原 restore")
    n = store.restore()
    unreg = steps.step_unregister(game, log)
    stale = sweep_tmp(guards.plan_targets(game, data_dir)[2])
    if stale:
        log.say("顺带清掉 %d 个残留临时文件" % stale)
    steps.prune_art_dirs(game, log)
    if n or unreg:
        if store.unrestored:
            log.ok("能还原的 %d 个文件已回到安装前的状态；上面列出的 %d 个本机没有原版备份（存档不受影响）"
                   % (n, len(store.unrestored)))
        else:
            log.ok("游戏文件已回到安装前的状态（存档不受影响）")
    return 0 if (n or unreg) else 1


def cmd_status(args, log, data_dir, app_dir):
    gate = gate_index(load_gate(data_dir))
    game = locate_game(log, args.dir, gate=gate)
    if not game:
        return 2
    log.step("版本与状态")
    info = gate.get("Assembly-CSharp.dll")
    dll = os.path.join(game.managed, "Assembly-CSharp.dll")
    if info and os.path.isfile(dll):
        cur = sha256_file(dll)
        if cur == info["pristine_sha256"]:
            log.ok("程序集: 原版（未安装本 MOD）")
        elif cur == info["patched_sha256"]:
            log.ok("程序集: 已安装本 MOD")
        else:
            log.fail("程序集: 被其他改动过，sha256=%s" % cur[:16])
    helper = os.path.join(game.managed, "GH2EncyTabs.dll")
    log.ok("辅助模块: %s" % ("已安装" if os.path.isfile(helper) else "未安装"))
    for d in steps.ART_DIRS:
        p = os.path.join(game.root, d)
        n = len([f for f in os.listdir(p) if f.lower().endswith(".png")]) if os.path.isdir(p) else 0
        log.ok("重绘图片 %s/: %d 张" % (d, n))
    store = BackupStore(game, log)
    log.ok("备份文件: %d 个" % len(store.data.get("files", {})))
    return 0


def cmd_detect(args, log, data_dir, app_dir):
    gate = gate_index(load_gate(data_dir))
    found = [detect.probe(p, gate) for p in detect.candidates()]
    if not found and args.deep:
        log.say("正在扫本机硬盘（最多 %d 层目录，约 %d 秒，只读）……"
                % (detect.SCAN_DEPTH, int(detect.SCAN_BUDGET)))
        found = [detect.probe(p, gate) for p in detect.deep_candidates()]
    if args.json:
        # game paths here can be Japanese or Chinese; a console codepage (cp932, cp936) would raise
        # on them. Machine output is always UTF-8 bytes.
        out = json.dumps({"game": detect.EXE, "deep": bool(args.deep), "found": found},
                         ensure_ascii=False) + "\n"
        sys.stdout.buffer.write(out.encode("utf-8"))
        sys.stdout.buffer.flush()
        return 0
    if not found:
        log.say("没能自动找到游戏目录%s。" % ("（也没扫到）" if args.deep else "；加 --deep 可以扫一遍硬盘"))
        return 1
    for n, info in enumerate(found, 1):
        log.say("  [%d] %s" % (n, detect.describe(info)))
        for note in info.get("notes", []):
            log.say("      - " + note)
    return 0


def main():
    ap = argparse.ArgumentParser(prog="gh2mod")
    ap.add_argument("mode", nargs="?", default="install",
                    choices=["install", "restore", "status", "detect"])
    ap.add_argument("--dir", help="game folder (skip the picker)")
    ap.add_argument("--home", help="unpack location")
    ap.add_argument("--data", help="data directory override")
    ap.add_argument("--json", action="store_true", help="detect: machine-readable output")
    ap.add_argument("--deep", action="store_true", help="detect: sweep the fixed drives too")
    args = ap.parse_args()

    home = find_home(args.home)
    data_dir = args.data or os.path.join(home, "data")
    if not os.path.isdir(data_dir):
        data_dir = os.path.join(REPO, "data")
    app_dir = os.path.join(home, "app")

    base = home if os.path.isdir(home) else os.getcwd()
    log = Log(os.path.join(base, "install-log.txt"))
    if args.json and args.mode == "detect":
        log.quiet = True          # stdout belongs to the machine reading --json

    log.say("GuiltyHell2 简体中文 + 界面优化 MOD")
    log.say("本程序不联网、不上传、不下载。")
    if args.mode == "install":
        rc = cmd_install(args, log, data_dir, app_dir)
    elif args.mode == "restore":
        rc = cmd_restore(args, log, data_dir, app_dir)
    elif args.mode == "detect":
        rc = cmd_detect(args, log, data_dir, app_dir)
    else:
        rc = cmd_status(args, log, data_dir, app_dir)
    return rc


if __name__ == "__main__":
    sys.exit(main())

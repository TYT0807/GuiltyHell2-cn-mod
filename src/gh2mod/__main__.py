"""Command line entry point.

  gh2mod install            pick (or pass) the game folder and apply every step
  gh2mod restore            put the backed-up originals back
  gh2mod status             report what this copy of the game currently looks like
  gh2mod install --dir X    non-interactive
"""
import argparse
import io
import json
import os
import sys

from .support import BackupStore, Game, Log, WriteAbort, pick_folder, sha256_file, sweep_tmp
from . import guards, steps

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


def locate_game(log, explicit):
    if explicit:
        root = _clean(explicit)
        if Game.looks_like_game(root):
            return Game(root)
        log.fail("that folder is not the game root (no GuiltyHell2_alpha.exe): %s" % root)
        return None
    env = os.environ.get("GH2MOD_DIR")
    if env and Game.looks_like_game(_clean(env)):
        return Game(_clean(env))
    log.say("请选择游戏所在的文件夹（就是能看到 GuiltyHell2_alpha.exe 的那一层）")
    for _attempt in range(3):
        chosen = pick_folder("选择 GuiltyHell2 游戏文件夹")
        if not chosen:
            log.say("没有选择文件夹，已取消。")
            return None
        if Game.looks_like_game(chosen):
            return Game(chosen)
        log.fail("这个文件夹看起来不是游戏目录，请重新选择（要选到 %s 这一层）" % "GuiltyHell2_alpha.exe")
    return None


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
    game = locate_game(log, args.dir)
    if not game:
        return 2
    log.say("游戏目录: %s" % game.root)
    gate = gate_index(load_gate(data_dir))
    store = BackupStore(game, log)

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

    stale = sweep_tmp(game.root)
    if stale:
        log.say("清理了上次中断留下的 %d 个临时文件" % stale)
    if store.data.get("files"):
        log.say("备份清单已存在（%d 个文件），原始副本不会被覆盖" % len(store.data["files"]))

    baseline = store.snapshot()
    plan = [
        ("剧本对白 Messages/Chinese_s", steps.step_dialogue),
        ("数据库文本表 chinese_s_*", steps.step_bundles),
        ("程序内标签 + 图鉴/页签/小地图修复", lambda *a: steps.step_assembly(*a, app_dir=app_dir)),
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


def cmd_restore(args, log, data_dir, app_dir):
    game = locate_game(log, args.dir)
    if not game:
        return 2
    store = BackupStore(game, log)
    log.step("还原 restore")
    n = store.restore()
    stale = sweep_tmp(game.root)
    if stale:
        log.say("顺带清掉 %d 个残留临时文件" % stale)
    if n:
        log.ok("游戏文件已回到安装前的状态（存档不受影响）")
    return 0 if n else 1


def cmd_status(args, log, data_dir, app_dir):
    game = locate_game(log, args.dir)
    if not game:
        return 2
    gate = gate_index(load_gate(data_dir))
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
    store = BackupStore(game, log)
    log.ok("备份文件: %d 个" % len(store.data.get("files", {})))
    return 0


def main():
    ap = argparse.ArgumentParser(prog="gh2mod")
    ap.add_argument("mode", nargs="?", default="install", choices=["install", "restore", "status"])
    ap.add_argument("--dir", help="game folder (skip the picker)")
    ap.add_argument("--home", help="unpack location")
    ap.add_argument("--data", help="data directory override")
    args = ap.parse_args()

    home = find_home(args.home)
    data_dir = args.data or os.path.join(home, "data")
    if not os.path.isdir(data_dir):
        data_dir = os.path.join(REPO, "data")
    app_dir = os.path.join(home, "app")

    base = home if os.path.isdir(home) else os.getcwd()
    log = Log(os.path.join(base, "install-log.txt"))

    log.say("GuiltyHell2 简体中文 + 界面优化 MOD")
    log.say("本程序不联网、不上传、不下载。")
    if args.mode == "install":
        rc = cmd_install(args, log, data_dir, app_dir)
    elif args.mode == "restore":
        rc = cmd_restore(args, log, data_dir, app_dir)
    else:
        rc = cmd_status(args, log, data_dir, app_dir)
    return rc


if __name__ == "__main__":
    sys.exit(main())

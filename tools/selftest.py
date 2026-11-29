"""End-to-end installer test on a synthetic game tree. Dev-only; needs tools/dev_paths.json.

Builds a throwaway folder that looks like the game (real Managed dlls, pristine bundles from the
local backups, script files copied from the Japanese language folder so the anchor gate has
something to compare against), then runs install -> install again -> restore and asserts the
result at each stage.
"""
import ctypes
import io
import json
import os
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
from build_data import GAME, WORK, sha  # noqa: E402

T = os.path.join(WORK, "_modrepo_build", "selftest-game")
DATA = os.path.join(REPO, "data")
# GH2MOD_HOME=dist/GuiltyHell2Mod + GH2MOD_PY=<staged runtime> replay the release zip as a player sees it
HOME = os.environ.get("GH2MOD_HOME") or REPO
BIN = None if HOME != REPO else (os.environ.get("GH2MOD_BIN") or os.path.join(REPO, "bin"))
PY = os.environ.get("GH2MOD_PY") or sys.executable

failures = []


def check(cond, msg):
    print(("  ok   " if cond else "  FAIL ") + msg)
    if not cond:
        failures.append(msg)


def run(mode):
    env = dict(os.environ)
    if HOME == REPO:
        env["PYTHONPATH"] = os.path.join(REPO, "src")
    # the assertions below look for chinese text in the captured pipe; without this the child
    # writes the console codepage (cp936) and the harness decodes it as utf-8
    env["PYTHONIOENCODING"] = "utf-8"
    if BIN:
        env["GH2MOD_BIN"] = BIN
    p = subprocess.run([PY, "-m", "gh2mod", mode, "--dir", T, "--home", HOME],
                       capture_output=True, text=True, encoding="utf-8", errors="replace", env=env)
    return p


def build_tree():
    if os.path.isdir(T):
        shutil.rmtree(T, ignore_errors=True)
    src_data = os.path.join(GAME, "GuiltyHell2_alpha_Data")
    dst_data = os.path.join(T, "GuiltyHell2_alpha_Data")
    os.makedirs(dst_data)
    shutil.copy2(os.path.join(GAME, "GuiltyHell2_alpha.exe"), os.path.join(T, "GuiltyHell2_alpha.exe"))

    shutil.copytree(os.path.join(src_data, "Managed"), os.path.join(dst_data, "Managed"))
    helper = os.path.join(dst_data, "Managed", "GH2EncyTabs.dll")
    if os.path.isfile(helper):
        os.remove(helper)
    shutil.copy2(os.path.join(WORK, "backup_managed", "Assembly-CSharp.dll"),
                 os.path.join(dst_data, "Managed", "Assembly-CSharp.dll"))

    boot = json.load(io.open(os.path.join(src_data, "RuntimeInitializeOnLoads.json"), encoding="utf-8-sig"))
    lst = boot["root"]
    boot_before = len(lst)
    lst[:] = [e for e in lst if not (isinstance(e, dict) and "GH2EncyTabs" in str(e.get("assemblyName", "")))]
    io.open(os.path.join(dst_data, "RuntimeInitializeOnLoads.json"), "w", encoding="utf-8").write(
        json.dumps(boot, ensure_ascii=False, indent=4))
    print("  boot entries %d -> %d" % (boot_before, len(lst)))

    msgs = os.path.join(dst_data, "StreamingAssets", "Files", "Messages")
    os.makedirs(msgs)
    shutil.copytree(os.path.join(src_data, "StreamingAssets", "Files", "Messages", "Japanese"),
                    os.path.join(msgs, "Japanese"))
    os.makedirs(os.path.join(msgs, "Chinese_s"))
    for f in os.listdir(os.path.join(msgs, "Japanese")):
        if f.endswith(".txt"):
            shutil.copy2(os.path.join(msgs, "Japanese", f), os.path.join(msgs, "Chinese_s", f))
    # three files pre-installed so the skip path is exercised too
    live_cn = os.path.join(src_data, "StreamingAssets", "Files", "Messages", "Chinese_s")
    for f in sorted(os.listdir(live_cn))[:3]:
        shutil.copy2(os.path.join(live_cn, f), os.path.join(msgs, "Chinese_s", f))

    for rel in [("Assets", "StreamingAssets", "GH2Bundles"), ("GuiltyHell2_alpha_Data", "StreamingAssets", "GH2Bundles")]:
        d = os.path.join(T, *rel)
        os.makedirs(d)
        for f in os.listdir(os.path.join(WORK, "backup_bundles")):
            if f.startswith("chinese_s_"):
                shutil.copy2(os.path.join(WORK, "backup_bundles", f), os.path.join(d, f))


def main():
    if BIN and not os.path.isdir(BIN):
        os.makedirs(BIN, exist_ok=True)
    print("== runner: %s" % PY)
    print("== home:    %s" % HOME)
    print("== build synthetic tree")
    build_tree()
    gate = json.load(io.open(os.path.join(DATA, "known_good.json"), encoding="utf-8"))["files"]

    dll = os.path.join(T, "GuiltyHell2_alpha_Data", "Managed", "Assembly-CSharp.dll")
    check(sha(dll) == gate["Assembly-CSharp.dll"]["pristine_sha256"], "test tree starts pristine")

    print("== install #1")
    p = run("install")
    print((p.stdout or "").encode(sys.stdout.encoding or "utf-8", "replace").decode(sys.stdout.encoding or "utf-8", "replace"))
    if p.returncode != 0:
        print("STDERR", p.stderr[-2000:])
    check(p.returncode == 0, "install exits 0")
    check(sha(dll) == gate["Assembly-CSharp.dll"]["patched_sha256"], "assembly reproduces the tested bytes")
    check(os.path.isfile(os.path.join(T, "GuiltyHell2_alpha_Data", "Managed", "GH2EncyTabs.dll")), "helper dll deployed")
    boot = json.load(io.open(os.path.join(T, "GuiltyHell2_alpha_Data", "RuntimeInitializeOnLoads.json"), encoding="utf-8-sig"))
    lst = boot["root"]
    check(any("GH2EncyTabs" in str(e.get("assemblyName", "")) for e in lst), "boot entry registered")

    patched = 0
    for name, info in gate.items():
        if not name.startswith("chinese_s_"):
            continue
        for rel in [("Assets", "StreamingAssets", "GH2Bundles"), ("GuiltyHell2_alpha_Data", "StreamingAssets", "GH2Bundles")]:
            pth = os.path.join(T, *rel, name)
            if os.path.isfile(pth):
                if sha(pth) == info["patched_sha256"]:
                    patched += 1
                elif info.get("pristine_sha256") and sha(pth) == info["pristine_sha256"]:
                    failures.append("%s left untouched" % name)
    check(patched >= 20, "bundles rewritten in both folders (%d copies match the tested bytes)" % patched)

    cn = os.path.join(T, "GuiltyHell2_alpha_Data", "StreamingAssets", "Files", "Messages", "Chinese_s")
    written = len([f for f in os.listdir(cn) if f.endswith(".txt")])
    check(written >= 240, "dialogue files present (%d)" % written)
    sample = io.open(os.path.join(cn, "airihouse.txt"), encoding="utf-8-sig").read()
    check("我一直恭候着您" in sample, "dialogue content is the translation")

    print("== install #2 (idempotency)")
    before = {f: sha(os.path.join(cn, f)) for f in os.listdir(cn)}
    dll_before = sha(dll)
    p2 = run("install")
    print((p2.stdout or "").encode(sys.stdout.encoding or "utf-8", "replace").decode(sys.stdout.encoding or "utf-8", "replace"))
    check(p2.returncode == 0, "second install exits 0")
    check(sha(dll) == dll_before, "assembly not rewritten twice")
    check(all(sha(os.path.join(cn, f)) == h for f, h in before.items()), "dialogue unchanged on re-run")
    check("already" in (p2.stdout or "").lower() or "nothing to do" in (p2.stdout or "").lower(), "second run reports it did nothing")

    print("== install #3 (idempotency again)")
    p2b = run("install")
    check(p2b.returncode == 0, "third install exits 0")
    check(sha(dll) == gate["Assembly-CSharp.dll"]["patched_sha256"], "assembly still the tested bytes after a third run")

    print("== restore")
    p3 = run("restore")
    print((p3.stdout or "").encode(sys.stdout.encoding or "utf-8", "replace").decode(sys.stdout.encoding or "utf-8", "replace"))
    check(p3.returncode == 0, "restore exits 0")
    check(sha(dll) == gate["Assembly-CSharp.dll"]["pristine_sha256"], "assembly back to original")
    for rel in [("Assets", "StreamingAssets", "GH2Bundles"), ("GuiltyHell2_alpha_Data", "StreamingAssets", "GH2Bundles")]:
        for name, info in gate.items():
            if name.startswith("chinese_s_") and info.get("pristine_sha256"):
                pth = os.path.join(T, *rel, name)
                if os.path.isfile(pth):
                    check(sha(pth) == info["pristine_sha256"], "bundle restored: %s" % name)
                    break
    boot = json.load(io.open(os.path.join(T, "GuiltyHell2_alpha_Data", "RuntimeInitializeOnLoads.json"), encoding="utf-8-sig"))
    lst = boot["root"]
    check(not any("GH2EncyTabs" in str(e.get("assemblyName", "")) for e in lst), "boot entry removed")
    check(not os.path.isfile(os.path.join(T, "GuiltyHell2_alpha_Data", "Managed", "GH2EncyTabs.dll")), "helper dll removed")
    jp_only = [f for f in os.listdir(cn) if f.endswith(".txt")]
    check(len(jp_only) >= 155, "dialogue files restored (%d)" % len(jp_only))

    print("== guards: 拒绝写入必须零改动")
    sys.path.insert(0, os.path.join(REPO, "src"))
    from gh2mod import guards  # noqa: E402
    pristine_dll = gate["Assembly-CSharp.dll"]["pristine_sha256"]
    bdir = os.path.join(T, "MOD-backup")
    if os.path.isdir(bdir):
        shutil.rmtree(bdir, ignore_errors=True)

    # a) the dll is held open by another process the way Unity holds a mapped image
    h = guards._K32.CreateFileW(dll, guards.GENERIC_WRITE, guards.FILE_SHARE_READ, None,
                                guards.OPEN_EXISTING, 0, None)
    check(h not in (None, guards.INVALID), "harness can open the dll for the lock test")
    p4 = run("install")
    guards._K32.CloseHandle(ctypes.c_void_p(h))
    check(p4.returncode == 2, "locked assembly -> install refuses (exit 2)")
    check("占用" in (p4.stdout or ""), "refusal names the reason in chinese")
    check(sha(dll) == pristine_dll, "locked assembly -> dll byte-identical to original")
    check(not os.path.isdir(bdir), "locked assembly -> no backup dir was even created")

    # b) read-only attribute (protected folder / right-click read-only)
    os.chmod(dll, 0o444)
    p5 = run("install")
    os.chmod(dll, 0o666)
    check(p5.returncode == 2, "read-only assembly -> install refuses")
    check(sha(dll) == pristine_dll, "read-only assembly -> untouched")

    # c) leftovers from an interrupted run get swept
    if os.path.isdir(bdir):
        shutil.rmtree(bdir, ignore_errors=True)
    junk = os.path.join(T, "GuiltyHell2_alpha_Data", "Managed", "~gh2mod-Assembly-CSharp.dll.tmp")
    io.open(junk, "w").write("junk")
    p6 = run("install")
    check(p6.returncode == 0, "install after a crash still completes")
    check(not os.path.isfile(junk), "stale staging file swept")
    run("restore")
    if os.path.isdir(bdir):
        shutil.rmtree(bdir, ignore_errors=True)

    # d) a mid-run write failure must roll back everything this run touched
    block = os.path.join(bdir, "files", "GuiltyHell2_alpha_Data", "RuntimeInitializeOnLoads.json")
    os.makedirs(block)
    p7 = run("install")
    check(p7.returncode == 1, "unwritable backup slot -> install aborts")
    check("已还原" in (p7.stdout or ""), "failure path reports the automatic rollback")
    check(sha(dll) == pristine_dll, "rollback restored Assembly-CSharp.dll")
    for rel in [("Assets", "StreamingAssets", "GH2Bundles"), ("GuiltyHell2_alpha_Data", "StreamingAssets", "GH2Bundles")]:
        for name, info in gate.items():
            if name.startswith("chinese_s_") and info.get("pristine_sha256"):
                pth = os.path.join(T, *rel, name)
                if os.path.isfile(pth):
                    check(sha(pth) == info["pristine_sha256"], "rollback restored a bundle (%s)" % name)
                    break
    check(not os.path.isfile(os.path.join(T, "GuiltyHell2_alpha_Data", "Managed", "GH2EncyTabs.dll")),
          "rollback removed the added helper dll")
    boot = json.load(io.open(os.path.join(T, "GuiltyHell2_alpha_Data", "RuntimeInitializeOnLoads.json"), encoding="utf-8-sig"))
    check(not any("GH2EncyTabs" in str(e.get("assemblyName", "")) for e in boot["root"]), "rollback removed the boot entry")
    man = os.path.join(bdir, "manifest.json")
    if os.path.isfile(man):
        left = json.load(io.open(man, encoding="utf-8"))["files"]
        check(not left, "manifest carries no stale entries after rollback (%d left)" % len(left))
    shutil.rmtree(block, ignore_errors=True)

    # e) a tampered manifest must not be able to write outside the game folder
    if os.path.isdir(bdir):
        shutil.rmtree(bdir, ignore_errors=True)
    os.makedirs(os.path.join(bdir, "files"))
    escape = os.path.join(os.path.dirname(T), "gh2mod-escape.txt")
    if os.path.isfile(escape):
        os.remove(escape)
    io.open(os.path.join(bdir, "files", "x.txt"), "w").write("backup")
    json.dump({"version": 1, "created": "x", "files": {
        "../../gh2mod-escape.txt": {"sha256": sha(os.path.join(bdir, "files", "x.txt")), "size": 6}}},
        io.open(man, "w", encoding="utf-8"), ensure_ascii=False)
    p8 = run("restore")
    check(not os.path.isfile(escape), "manifest with ../ key cannot write outside the game folder")
    check("不正常" in (p8.stdout or "") or p8.returncode != 0, "restore flags the bad key")
    if os.path.isdir(bdir):
        shutil.rmtree(bdir, ignore_errors=True)

    # f) the art recipes are read at install time with no game open, so their own
    #    consistency has to be checked here rather than discovered by a player
    print("== art: 配方完整性")
    sys.path.insert(0, os.path.join(REPO, "src"))
    artgen = None
    try:
        from gh2mod import artgen, steps  # noqa: F401
    except Exception as e:
        check(False, "artgen imports: %s: %s" % (type(e).__name__, e))
    if artgen:
        (baked, helps, font), err = artgen.load_recipes(os.path.join(DATA, "art"))
        check(err is None, "art recipes load (%s)" % (err or "ok"))
        check(len(baked or []) == 12 and len(helps or []) == 10,
              "recipes cover 12 baked sheets + 10 help illustrations")
        reg = [r for e in (baked or []) + (helps or []) for r in e["regions"]]
        check(len(reg) == 115, "%d repaint regions in total" % len(reg))
        check(all(r.get("cn") for r in reg), "every region carries its chinese string")
        check(all(r.get("method") for r in reg), "every region names its erase model")
        box = [r["box"] for r in reg]
        check(all(b[0] < b[2] and b[1] < b[3] for b in box), "every region box has positive area")
        check(all(b[0] >= 0 and b[1] >= 0 for b in box), "no region starts off-canvas")
        fit = [("%s[%d]" % (e["sprite"], i), r) for e in (helps or [])
               for i, r in enumerate(e["regions"])
               if r["box"][2] > e["width"] or r["box"][3] > e["height"]]
        check(not fit, "every help region fits the canvas it is drawn on (%s)" % (fit[:2] or "ok"))
        check(font and os.path.isfile(font) and os.path.getsize(font) < 400 * 1024,
              "subset font ships beside the recipes (%d KB)"
              % ((os.path.getsize(font) // 1024) if font and os.path.isfile(font) else -1))

        # g) the risky part of the generated files is not the drawing, it is what
        #    restore() does with them: ours get deleted, the player's get put back
        print("== art: 生成文件的备份语义")
        class Quiet(object):
            def say(self, m):
                pass

            def ok(self, m):
                print("   [ok] " + m)

            def fail(self, m):
                print("   [X] " + m)

        from PIL import Image
        from gh2mod.support import BackupStore, Game, load_patched_map
        tex = os.path.join(T, "_tex_cn")
        if os.path.isdir(tex):
            shutil.rmtree(tex)
        os.makedirs(tex)
        store = BackupStore(Game(T), Quiet())
        if os.path.isfile(store.path):
            os.remove(store.path)
        red = Image.new("RGBA", (8, 8), (255, 0, 0, 255))
        green = Image.new("RGBA", (8, 8), (0, 255, 0, 255))
        check(artgen._save_png(red, tex, "mine_generated", store, Quiet(), "png") == 1,
              "a generated png is written")
        check(artgen._save_png(red, tex, "mine_generated", store, Quiet(), "png") == 0,
              "writing the same bytes again changes nothing (idempotent)")
        check(store.data["files"].get("_tex_cn/mine_generated.png", {}).get("added") is True,
              "a png we created is recorded as added, not as an edit")
        player = os.path.join(tex, "player_own.png")
        io.open(player, "wb").write(b"the player put this here")
        want = sha(player)
        artgen._save_png(green, tex, "player_own", store, Quiet(), "png")
        rec = store.data["files"].get("_tex_cn/player_own.png", {})
        check(not rec.get("added") and rec.get("sha256") == want,
              "a png the player already had is backed up with its original hash")
        check(sha(os.path.join(T, "MOD-backup", "files", "_tex_cn", "player_own.png")) == want,
              "the player's original bytes really are in the backup tree")
        store.restore()
        check(not os.path.isfile(os.path.join(tex, "mine_generated.png")),
              "restore deletes a png the install generated")
        check(sha(player) == want, "restore hands the player's own png back intact")
        check(steps.prune_art_dirs(Game(T), Quiet()) == 0,
              "a folder the player still has something in is not removed")
        os.remove(player)
        check(steps.prune_art_dirs(Game(T), Quiet()) == 1, "an emptied generated folder is removed")

        # h) the one state that can silently defeat restore: the tree is already patched and
        #    MOD-backup is gone. Those bytes must never be filed away as the player's original.
        print("== 备份污染: 已是成品的文件不能当原版")
        class Recorder(Quiet):
            def __init__(self):
                self.lines = []

            def say(self, m):
                self.lines.append(m)

            def ok(self, m):
                self.lines.append(m)

            def fail(self, m):
                self.lines.append(m)

        bak = os.path.join(T, "MOD-backup")
        if os.path.isdir(bak):
            shutil.rmtree(bak, ignore_errors=True)
        mod = os.path.join(T, "Managed")
        if os.path.isdir(mod):
            shutil.rmtree(mod, ignore_errors=True)
        os.makedirs(mod)
        dll = os.path.join(mod, "Assembly-CSharp.dll")
        io.open(dll, "wb").write(b"THE PREVIOUS RUN OF THIS MOD")
        rl = Recorder()
        poisoned = BackupStore(Game(T), rl, patched={"assembly-csharp.dll": sha(dll)})
        poisoned.protect(dll)
        check(poisoned.data["files"].get("Managed/Assembly-CSharp.dll", {}).get("lost") is True,
              "an untracked target that already carries our output is marked lost")
        check(not os.path.isfile(os.path.join(bak, "files", "Managed", "Assembly-CSharp.dll")),
              "patched bytes never enter the backup tree")
        io.open(dll, "wb").write(b"A FRESH PATCH")
        keep = sha(dll)
        handled = poisoned.restore()
        check(sha(dll) == keep, "restore leaves a lost file alone instead of restoring our own bytes")
        check(any("没有原版可还原" in m for m in rl.lines), "restore says out loud that some files have no original")
        check(poisoned.unrestored == ["Managed/Assembly-CSharp.dll"], "the lost file is handed back to the caller")
        check(handled >= 1, "a restore that only had lost files still reports what it handled")
        real = os.path.join(mod, "Real.dll")
        io.open(real, "wb").write(b"what the author shipped")
        want2 = sha(real)
        poisoned.protect(real)
        check(not poisoned.data["files"]["Managed/Real.dll"].get("lost"),
              "a target that is not our output is still backed up normally")
        io.open(real, "wb").write(b"patched")
        poisoned.restore()
        check(sha(real) == want2, "the genuine original still comes back")
        baseline2 = set(k for k in poisoned.data["files"] if k != "Managed/Assembly-CSharp.dll")
        poisoned.rollback(baseline2)
        check("Managed/Assembly-CSharp.dll" in poisoned.data["files"],
              "rollback keeps the lost entry: it is the only record that the file was never revertible")

        # the pre-flight sentence the player reads before any of this happens
        real_map = load_patched_map(DATA)
        check(real_map.get("assembly-csharp.dll") == gate["Assembly-CSharp.dll"]["patched_sha256"],
              "known_good hands the installer the patched hashes, keyed by lowercase basename")
        bundle_dir = os.path.join(T, "GuiltyHell2_alpha_Data", "StreamingAssets", "GH2Bundles")
        bundle = next((os.path.join(bundle_dir, f) for f in sorted(os.listdir(bundle_dir))
                       if f.startswith("chinese_s_")), None)
        check(bundle is not None, "the test tree still has a chinese_s_* bundle to point at")
        guess = BackupStore(Game(T), Quiet(),
                            patched={os.path.basename(bundle).lower(): sha(bundle)})
        check(guards.stranded_targets(Game(T), guess, [bundle]) == [Game(T).rel(bundle)],
              "preflight names a target whose bytes are already our output")
        honest = BackupStore(Game(T), Quiet(), patched=real_map)
        check(guards.stranded_targets(Game(T), honest, [bundle]) == [],
              "a target that is not our output is not reported")
        check(guards.stranded_targets(Game(T), BackupStore(Game(T), Quiet()), [bundle]) == [],
              "with no patched map nothing is reported either (it never guesses)")

        print("== 还原自愈 / 路径消毒 / 临时文件范围")
        from gh2mod import support  # noqa: E402
        from gh2mod.support import sweep_tmp  # noqa: E402
        from PIL import Image  # noqa: E402

        boot = Game(T).boot_file
        base = json.dumps({"root": [{"assemblyName": "Assembly-CSharp", "nameSpace": "",
                                     "className": "RuntimeStats", "methodName": "Start",
                                     "loadTypes": 2, "isUnityClass": False}]},
                          ensure_ascii=False, indent=4)
        ours = json.dumps({"root": json.loads(base)["root"] + [dict(steps.BOOT_ENTRY)]},
                          ensure_ascii=False, indent=4)
        io.open(boot, "w", encoding="utf-8", newline="").write(base)
        check(not steps.boot_registers_helper(base), "Unity's own document does not register our helper")
        check(steps.step_unregister(Game(T), Quiet()) == 0, "nothing to strip means nothing is rewritten")
        io.open(boot, "w", encoding="utf-8", newline="").write(ours)
        check(steps.boot_registers_helper(ours), "our registration is recognised in the boot list")
        rl2 = Recorder()
        check(steps.step_unregister(Game(T), rl2) == 1,
              "restore strips our boot registration even when no backup exists to put back")
        check(io.open(boot, encoding="utf-8", newline="").read() == base,
              "stripping the entry leaves exactly the bytes Unity wrote")
        io.open(boot, "w", encoding="utf-8", newline="").write(
            json.dumps(json.loads(ours), separators=(",", ":")))
        rl3 = Recorder()
        check(steps.step_unregister(Game(T), rl3) == 0 and any("原样保留" in m for m in rl3.lines),
              "a document we could not have written is refused, not reformatted")

        legal = ["OBJ_ミレーのカジノ", "仮置き工事中1", "raberu_comp", "help.page1"]
        illegal = [r"..\GuiltyHell2_alpha_Data\Save\x", "C:/windows/x", "a/b", "con.png",
                   "nul", "..", "  ", "x.", ""]
        check(all(artgen.is_safe_output_name(n) for n in legal), "real recipe names stay legal")
        check(not any(artgen.is_safe_output_name(n) for n in illegal),
              "a recipe name that reads as a path is refused")
        rl4 = Recorder()
        escaped = os.path.join(T, "escapecase")
        check(artgen._save_png(Image.new("RGB", (2, 2)), escaped, r"..\escape.png",
                               None, rl4, "probe") == 0 and not os.path.isdir(escaped),
              "_save_png never creates the output folder for an unsafe name")

        managed = Game(T).managed
        os.makedirs(managed, exist_ok=True)
        mine = os.path.join(managed, support.TMP_PREFIX + "left.tmp")
        elsewhere = os.path.join(T, "PlayerFolders")
        os.makedirs(elsewhere, exist_ok=True)
        theirs = os.path.join(elsewhere, support.TMP_PREFIX + "player.tmp")
        for p in (mine, theirs):
            io.open(p, "wb").write(b"x")
        check(sweep_tmp([managed]) == 1 and not os.path.isfile(mine) and os.path.isfile(theirs),
              "the temp sweep cleans the folders this MOD writes to, not the whole game tree")
        os.remove(theirs)

        class NoManifest:
            data = {"files": {}}

        helper = os.path.join(managed, "GH2EncyTabs.dll")
        io.open(boot, "w", encoding="utf-8", newline="").write(base)
        if os.path.isfile(helper):
            os.remove(helper)
        check(guards.orphan_install(Game(T), NoManifest()) is False,
              "a tree with neither our helper nor our registration is not called an orphan install")
        io.open(helper, "wb").write(b"MZ")
        check(guards.orphan_install(Game(T), NoManifest()) is True,
              "our helper sitting there with no MOD-backup is named before anything is written")
        check(guards.orphan_install(Game(T), BackupStore(Game(T), Quiet())) is False,
              "as long as a manifest exists the installer considers itself able to undo its work")
        os.remove(helper)
        io.open(boot, "w", encoding="utf-8", newline="").write(ours)
        check(guards.orphan_install(Game(T), NoManifest()) is True,
              "a boot registration with no manifest behind it is caught the same way")
        io.open(boot, "w", encoding="utf-8", newline="").write(base)

    # the translation itself: no Japanese kana may land in text the renderer can show
    p9 = subprocess.run([sys.executable, os.path.join(REPO, "tools", "check_residue.py")],
                        capture_output=True, cwd=REPO)
    out9 = (p9.stdout or b"").decode("utf-8", "replace") + (p9.stderr or b"").decode("utf-8", "replace")
    check(p9.returncode == 0, "check_residue: no visible Japanese kana in the shipped data")
    for line in out9.strip().split("\n")[-3:]:
        print("   " + line)

    # the chooser a player actually drives: no target without an explicit yes
    p10 = subprocess.run([sys.executable, os.path.join(REPO, "tools", "test_wizard.py")],
                         capture_output=True, cwd=REPO)
    out10 = (p10.stdout or b"").decode("utf-8", "replace") + (p10.stderr or b"").decode("utf-8", "replace")
    check(p10.returncode == 0, "test_wizard: the folder chooser needs an explicit yes")
    for line in out10.strip().split("\n")[-2:]:
        print("   " + line)

    print("")
    print("RESULT: %s (%d failures)" % ("PASS" if not failures else "FAIL", len(failures)))
    for f in failures[:20]:
        print("   - " + f)
    return 1 if failures else 0


sys.exit(main())

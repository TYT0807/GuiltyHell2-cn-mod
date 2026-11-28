"""End-to-end installer test on a synthetic game tree. Dev-only; needs tools/dev_paths.json.

Builds a throwaway folder that looks like the game (real Managed dlls, pristine bundles from the
local backups, script files copied from the Japanese language folder so the anchor gate has
something to compare against), then runs install -> install again -> restore and asserts the
result at each stage.
"""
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

    print("")
    print("RESULT: %s (%d failures)" % ("PASS" if not failures else "FAIL", len(failures)))
    for f in failures[:20]:
        print("   - " + f)
    return 1 if failures else 0


sys.exit(main())

"""The patch steps. Each one is idempotent, refuses to work on a file it does not recognise, and
backups up through the store before any write.

Order matters only inside `assembly` (the string heap is rewritten before Cecil re-serialises the
method bodies - the two orders do not produce the same bytes). The other steps are independent of
each other.
"""
import atexit
import io
import json
import os
import shutil
import subprocess
import tempfile

from . import usheap
from .support import sha256_file, read_text, write_text, atomic_copy, WriteAbort

IL_TIMEOUT = 300
_LEFTOVERS = []

HELPER_ASSEMBLY = "GH2EncyTabs"
BOOT_ENTRY = {"assemblyName": HELPER_ASSEMBLY, "nameSpace": HELPER_ASSEMBLY, "className": "Hooks",
              "methodName": "Boot", "loadTypes": 0, "isUnityClass": False}


def _labels(text):
    import re
    return set(re.findall(r"^\*([A-Za-z0-9_.\-]+)\s*$", text, re.M))


def _rows_of(doc):
    """The registration list inside a parsed RuntimeInitializeOnLoads document, or None when the
    document is not shaped the way Unity writes it."""
    if isinstance(doc, dict) and isinstance(doc.get("root"), list):
        return doc["root"]
    return doc if isinstance(doc, list) else None


def boot_rows(text):
    try:
        doc = json.loads(text)
    except ValueError:
        return None
    return _rows_of(doc)


def boot_registers_helper(text):
    rows = boot_rows(text)
    return bool(rows) and any(isinstance(e, dict) and e.get("assemblyName") == HELPER_ASSEMBLY
                              for e in rows)


def _without_ours(rows):
    return [e for e in rows if not (isinstance(e, dict) and e.get("assemblyName") == HELPER_ASSEMBLY)]


def boot_unpatch(text):
    """The document with only our registration removed.

    Unity writes this file as indent=4 JSON, so re-serialising gives its bytes back exactly; that
    property is what makes removal safe. When a file does not reproduce itself under the same
    round-trip we refuse to rewrite it rather than guess at somebody else's formatting.
    """
    try:
        doc = json.loads(text)
    except ValueError:
        return None
    rows = _rows_of(doc)
    if rows is None or json.dumps(doc, ensure_ascii=False, indent=4) != text:
        return None
    if isinstance(doc, dict):
        doc["root"] = _without_ours(rows)
    else:
        doc = _without_ours(rows)
    return json.dumps(doc, ensure_ascii=False, indent=4)


class Abort(Exception):
    pass


def _load_json(path):
    with io.open(path, encoding="utf-8") as f:
        return json.load(f)


# ---------------------------------------------------------------- dialogue

def step_dialogue(game, data_dir, store, log, gate):
    src = os.path.join(data_dir, "dialogue")
    if not os.path.isdir(src):
        log.fail("data/dialogue is missing")
        return 0
    targets = game.messages_dir
    if not os.path.isdir(targets):
        raise Abort("Messages/Chinese_s not found under %s" % game.data)

    others = []
    for d in game.other_languages:
        others.append(d)

    written = skipped = created = 0
    mismatch = []
    for name in sorted(os.listdir(src)):
        if not name.endswith(".txt"):
            continue
        with io.open(os.path.join(src, name), "rb") as fh:
            ours = fh.read().decode("utf-8")
        target = os.path.join(targets, name)
        if os.path.isfile(target):
            cur, enc = read_text(target)
            if cur.replace("\r\n", "\n").strip() == ours.replace("\r\n", "\n").strip():
                skipped += 1
                continue
            anchors = _labels(cur)
        else:
            enc = "utf-8-bom"
            anchors = None
            for d in others:
                alt = os.path.join(d, name)
                if os.path.isfile(alt):
                    anchors = _labels(read_text(alt)[0])
                    break
        if anchors is not None:
            mine = _labels(ours)
            missing = [a for a in mine if a not in anchors]
            if len(missing) > max(2, len(mine) // 10):
                mismatch.append("%s: %d/%d script anchors are not in the player's copy" % (name, len(missing), len(mine)))
                continue
        store.protect(target)
        write_text(target, ours, enc)
        if not os.path.exists(target):
            raise Abort("write failed: " + target)
        written += 1
        if anchors is None:
            created += 1

    for m in mismatch:
        log.fail("skipped for safety - " + m)
    log.ok("dialogue: %d file(s) written (%d of them newly added), %d already current"
           % (written, created, skipped))
    return written


# ---------------------------------------------------------------- bundle tables

def _find_dict_object(env, name):
    import UnityPy
    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        try:
            tree = obj.read_typetree()
        except Exception:
            continue
        if not isinstance(tree, dict):
            continue
        d = tree.get("dictionary")
        if isinstance(d, dict) and isinstance(d.get("list"), list):
            return obj, tree, d["list"]
    return None, None, None

def _read_rows(bundle_path, bundle):
    import UnityPy
    env = UnityPy.load(bundle_path)
    obj, _tree, items = _find_dict_object(env, bundle)
    if obj is None:
        raise Abort("%s: no key/value dictionary object found - unsupported bundle layout" % bundle)
    rows = {}
    for it in items:
        rows[str(it.get("Key"))] = str(it.get("Value"))
    del env, obj, items
    return rows


def _drop_later(path, tries=12, pause=0.25):
    """UnityPy keeps its file handle open for a moment after save(); retry instead of crashing.

    When the retries run out the tree is not lost, it is only undeletable *while this process is
    alive* - the interpreter holds the handle. The dir goes on a list that atexit sweeps, by which
    point every handle has been closed and the removal succeeds.
    """
    import time
    for _i in range(tries):
        try:
            if os.path.isdir(path):
                shutil.rmtree(path)
            elif os.path.isfile(path):
                os.remove(path)
            return True
        except OSError:
            time.sleep(pause)
    _LEFTOVERS.append(path)
    return False


def _sweep_leftovers():
    for path in list(_LEFTOVERS):
        shutil.rmtree(path, ignore_errors=True)
    del _LEFTOVERS[:]


atexit.register(_sweep_leftovers)


def step_bundles(game, data_dir, store, log, gate):
    tables_dir = os.path.join(data_dir, "tables")
    tables = sorted(n for n in os.listdir(tables_dir) if n.endswith(".json"))
    if not tables:
        raise Abort("data/tables is empty")
    try:
        import UnityPy  # noqa: F401
    except Exception as e:
        raise Abort("the bundled python runtime is incomplete (UnityPy missing): %s" % e)

    dirs = game.bundle_dirs()
    if len(dirs) != 2:
        raise Abort("this game layout needs two GH2Bundles folders, found %d" % len(dirs))

    changed = 0
    for tname in tables:
        table = _load_json(os.path.join(tables_dir, tname))
        values = table["values"] if "values" in table else table
        bundle = "chinese_s_" + tname[:-5]
        paths = [os.path.join(d, bundle) for d in dirs]
        if not all(os.path.isfile(p) for p in paths):
            log.say("  [?] %s: the game has no such table here - skipped" % bundle)
            continue
        if len({sha256_file(p) for p in paths}) != 1:
            raise Abort("%s: the two copies of this bundle already differ. Restore first." % bundle)

        # UnityPy keeps its file handle open on whatever it loads, and a held handle makes the
        # final os.replace() on that same file fail with ACCESS_DENIED. So every read happens
        # against a staged copy: the game's own bundle is only ever touched by the atomic swap.
        tmp = tempfile.mkdtemp(prefix="gh2mod-")
        try:
            seed = os.path.join(tmp, bundle)
            atomic_copy(paths[0], seed)
            have = _read_rows(seed, bundle)
            todo = {k: v for k, v in values.items() if isinstance(v, str) and have.get(k) != v}
            rec = (gate.get("bundles") or {}).get(bundle) or {}
            note = ""
            if rec.get("pristine_sha256") and sha256_file(paths[0]) != rec["pristine_sha256"]:
                note = " (not the exact version this MOD was built for)"
            if not todo:
                log.say("  [=] %s already translated" % bundle)
                continue

            out = _patch_one(seed, todo, os.path.join(tmp, "out"), bundle, have)
            after = _read_rows(out, bundle)
            for k, v in todo.items():
                if after.get(k) != v:
                    raise Abort("%s: verify failed for key %r" % (bundle, k))
            for k in have:
                if k not in todo and after.get(k) != have[k]:
                    raise Abort("%s: unrelated row %r changed" % (bundle, k))
            if len(after) < len(have):
                raise Abort("%s: row count went down (%d -> %d)" % (bundle, len(have), len(after)))
            for p in paths:
                store.protect(p)
            want = sha256_file(out)
            for p in paths:
                atomic_copy(out, p)
                if sha256_file(p) != want:
                    raise Abort("%s: 写回后校验不符 (%s)" % (bundle, p))
        finally:
            _drop_later(tmp)
        log.ok("%s: %d row(s) written%s" % (bundle, len(todo), note))
        changed += 1

    log.ok("tables: %d bundle(s) rewritten" % changed if changed else "tables: nothing to do")
    return changed


def _patch_one(bundle_path, todo, out_dir, bundle, have):
    import UnityPy
    if not os.path.isdir(out_dir):
        os.makedirs(out_dir)
    env = UnityPy.load(bundle_path)
    obj, tree, items = _find_dict_object(env, bundle)
    seen = set()
    for it in items:
        k = str(it.get("Key"))
        if k in todo:
            it["Value"] = todo[k]
            seen.add(k)
    for k, v in todo.items():
        if k not in seen:
            items.append({"Key": k, "Value": v})
    obj.save_typetree(tree)
    env.save(pack="original", out_path=out_dir)
    del env, obj, tree, items
    produced = [f for f in os.listdir(out_dir) if os.path.isfile(os.path.join(out_dir, f))]
    if len(produced) != 1:
        raise Abort("%s: expected one produced file, got %s" % (bundle, produced))
    out = os.path.join(out_dir, produced[0])
    if os.path.getsize(out) < 1000:
        raise Abort("%s: produced bundle is implausibly small (%d bytes)" % (bundle, os.path.getsize(out)))
    return out


# ---------------------------------------------------------------- assembly (strings + IL)

def step_assembly(game, data_dir, store, log, gate, app_dir=None):
    managed = game.managed
    dll = os.path.join(managed, "Assembly-CSharp.dll")
    if not os.path.isfile(dll):
        raise Abort("Assembly-CSharp.dll not found in %s" % managed)
    info = gate.get("Assembly-CSharp.dll")
    cur = sha256_file(dll)
    if not info:
        raise Abort("no version record for Assembly-CSharp.dll")
    if cur == info["patched_sha256"]:
        log.ok("assembly: already patched (exact match)")
        _deploy_helper(game, data_dir, store, log, app_dir)
        return 0
    if cur != info["pristine_sha256"]:
        raise Abort("Assembly-CSharp.dll is neither the original nor the version this MOD produces.\n"
                    "     Another mod is probably installed. Uninstall it, or use restore.bat first.")

    rows = _load_json(os.path.join(data_dir, "dll_literals.json"))["rows"]
    tmp = tempfile.mkdtemp(prefix="gh2mod-")
    try:
        work = os.path.join(tmp, "Assembly-CSharp.dll")
        atomic_copy(dll, work)
        applied = missing = 0
        for r in rows:
            n = usheap.replace_literal(work, r["from"], r["to"])
            applied += 1 if n else 0
            missing += 0 if n else 1
        if missing:
            log.say("  [?] %d label(s) not present in this build - left alone" % missing)
        log.ok("assembly: %d/%d UI labels rewritten in the string heap" % (applied, len(rows)))

        il_out = os.path.join(tmp, "Assembly-CSharp.final.dll")
        gh2il = _find_tool(tool_roots(app_dir, data_dir), "gh2il.exe")
        if not gh2il:
            raise Abort("gh2il.exe 不在包里（app/ 解压不完整）。\n"
                        "     IL 修复（图鉴页签、小地图、立绘）必须有它，安装已停止，程序集没有被改动。\n"
                        "     请把整个压缩包重新解压一次，不要在压缩包里直接运行。")
        # --expect is checked against the assembly installed in Managed/, not against `work`:
        # the heap rewrite above legitimately changed those bytes, and the copy is derived from
        # that file a moment ago. See Driver.cs.
        cmd = [gh2il, "apply", managed, work, il_out, "--expect", info["pristine_sha256"]]
        try:
            p = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8",
                               errors="replace", timeout=IL_TIMEOUT)
        except subprocess.TimeoutExpired:
            raise Abort("the IL stage timed out after %ds. Nothing was written." % IL_TIMEOUT)
        tail = [l for l in (p.stdout or "").splitlines() if l.startswith(("---", "all", "output", "FATAL", "version gate", "skip", "already"))]
        for l in tail[-14:]:
            log.say("      " + l)
        if p.returncode == 4:
            raise Abort("另一个程序说这份程序集不是本 MOD 支持的那一版。\n"
                        "     通常意味着已经装过，或者装了别的 MOD。先跑 restore.bat 再试。")
        if p.returncode == 6:
            raise Abort("这份程序集里已经有本 MOD 注入的痕迹（GH2EncyTabs 引用）。\n"
                        "     先跑 restore.bat 还原，再重新安装。")
        if p.returncode != 0 or not os.path.isfile(il_out):
            raise Abort("the IL stage failed (exit %d). Nothing was written." % p.returncode)
        final = il_out

        store.protect(dll)
        atomic_copy(final, dll)
        got = sha256_file(dll)
        if got != sha256_file(final):
            raise Abort("程序集写回后校验不符（%s），已停止" % got[:16])
        if got == info["patched_sha256"]:
            log.ok("assembly: verified byte-for-byte against the tested build")
        else:
            log.ok("assembly: written (hash differs from the tested build - %s)" % got[:16])
        _deploy_helper(game, data_dir, store, log, app_dir)
        return 1
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


# ---------------------------------------------------------------- baked art

ART_DIRS = ("_tex_cn", "_help_cn")


def step_art(game, data_dir, store, log, gate):
    """Regenerate the repainted bitmaps from the textures in this very copy of the game.

    The MOD cannot ship those images - they are the author's art with words drawn over
    them - so `data/art/` carries only the recipe and the pixels are rebuilt here. Unlike
    the other steps this one is allowed to fail: the art is the least essential layer, the
    text and interface fixes stand without it, and every png is written atomically, so a
    game we cannot read art from simply keeps its original pictures.

    The runtime treats a missing folder as "nothing to swap" (BakedTextFixer/HelpImageFixer
    check Directory.Exists), so leaving these two directories absent is a complete state.
    """
    art_dir = os.path.join(data_dir, "art")
    if not os.path.isdir(art_dir):
        log.say("  [?] data/art 不在包里 - 跳过图内文字重绘")
        return 0
    try:
        from . import artgen
    except Exception as e:
        log.fail("图内文字重绘缺少依赖（numpy/opencv/Pillow），已跳过：%s" % e)
        return 0
    try:
        n = artgen.generate(game, art_dir, log, store)
    except Exception as e:
        log.fail("图内文字重绘未完成（%s: %s），游戏会继续使用原始图片" % (type(e).__name__, e))
        return 0
    if n:
        log.ok("art: %d 张图现场重绘完成（用你自己游戏里的原图，包里不含任何游戏图像）" % n)
    return n


def prune_art_dirs(game, log):
    """Drop the generated folders once their pngs are gone - but only when they are empty,
    so a directory the player put something in is never taken away."""
    gone = 0
    for name in ART_DIRS:
        d = os.path.join(game.root, name)
        if not os.path.isdir(d):
            continue
        try:
            if not os.listdir(d):
                os.rmdir(d)
                gone += 1
        except OSError:
            pass
    if gone:
        log.ok("已移除生成的空目录 %d 个" % gone)
    return gone


# ---------------------------------------------------------------- helpers

def _find_tool(roots, name):
    for d in roots:
        if not d or not os.path.isdir(d):
            continue
        for root, _dirs, files in os.walk(d):
            if name in files:
                return os.path.join(root, name)
    return None


def tool_roots(app_dir, data_dir):
    """Binaries live in app/ inside the released zip and in bin/ when running from a git clone."""
    repo = os.path.dirname(os.path.dirname(os.path.abspath(data_dir.rstrip(os.sep)) or "."))
    return [app_dir, os.path.join(repo, "bin"),
            os.environ.get("GH2MOD_BIN"), os.path.dirname(os.path.abspath(__file__))]


def _deploy_helper(game, data_dir, store, log, app_dir):
    """Put GH2EncyTabs.dll next to Assembly-CSharp and register its boot method."""
    helper = _find_tool(tool_roots(app_dir, data_dir), "GH2EncyTabs.dll")
    dst = os.path.join(game.managed, "GH2EncyTabs.dll")
    if not helper or not os.path.isfile(helper):
        raise Abort("GH2EncyTabs.dll 不在包里（app/ 解压不完整）。\n"
                    "     图鉴页签、小地图、运行时残留都靠它，安装已停止，程序集没有被改动。\n"
                    "     请把整个压缩包重新解压一次，不要在压缩包里直接运行。")
    store.protect(dst)
    if not os.path.isfile(dst) or sha256_file(dst) != sha256_file(helper):
        atomic_copy(helper, dst)
        log.ok("helper: GH2EncyTabs.dll installed in Managed/")
    else:
        log.ok("helper: GH2EncyTabs.dll already installed")

    boot = game.boot_file
    if not os.path.isfile(boot):
        raise Abort("找不到 RuntimeInitializeOnLoads.json，辅助模块无法自动启动，安装已停止。")
    with io.open(boot, "rb") as f:
        raw = f.read()
    text = raw.decode("utf-8-sig")
    try:
        doc = json.loads(text)
    except ValueError:
        doc = None
    lst = _rows_of(doc) if doc is not None else None
    if lst is None:
        raise Abort("RuntimeInitializeOnLoads.json 读不出 Unity 的那份列表，安装已停止，没有改动它。")
    if boot_registers_helper(text):
        log.ok("helper: boot registration already present")
        return
    lst.append(dict(BOOT_ENTRY))
    store.protect(boot)
    write_text(boot, json.dumps(doc, ensure_ascii=False, indent=4),
               "utf-8-bom" if raw[:3] == b"\xef\xbb\xbf" else "utf-8")
    log.ok("helper: boot registration added to RuntimeInitializeOnLoads.json")


def step_unregister(game, log):
    """Restore-side cleanup: our boot registration must not outlive the assembly it points at.

    The manifest normally puts the original file back. When it cannot (MOD-backup was deleted and
    the file was never tracked), removing exactly the entry this MOD appends is still a complete
    undo - Unity writes this file as indent=4 JSON, so the bytes left behind are the original ones.
    """
    boot = game.boot_file
    if not os.path.isfile(boot):
        return 0
    with io.open(boot, "rb") as f:
        raw = f.read()
    text = raw.decode("utf-8-sig")
    if not boot_registers_helper(text):
        return 0
    stripped = boot_unpatch(text)
    if stripped is None:
        log.say("  [!] RuntimeInitializeOnLoads.json 里还留着本 MOD 的启动注册，但这份文件不是我们写得"
                "出来的格式，已原样保留。它会在启动日志里报一次找不到 GH2EncyTabs，不影响游戏运行。")
        return 0
    write_text(boot, stripped, "utf-8-bom" if raw[:3] == b"\xef\xbb\xbf" else "utf-8")
    log.ok("boot: 已从 RuntimeInitializeOnLoads.json 摘掉 GH2EncyTabs 注册")
    return 1

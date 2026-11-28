r"""Gate: no Japanese kana may reach the screen.

Why this exists: a raw kana grep over data/dialogue reports 2615 hits, and 2419 of them are in
places the game never renders. Line.cs (the script reader) drops a line that starts with '--' and
truncates at any later '--' (author comment), and treats a line starting with '*' (section key),
'$' (memory function) or '@' (portrait key) as a directive. Inside a rendered line, <...> markup is
either a command (sprite/sm/result/goto/branch/temp/sound/mul/quit/wait...), whose arguments are
asset names and save-data flag keys compared against the original Japanese identifiers, or a style
tag (color/size/b/alpha) whose BODY is what the player reads.

Choice labels in brackets are the subtle case. A label escaped `\\s_`, `\\so_` or `\\yd_` is a table
key, not text -- that is not folklore: the game's own chinese_s_story table has the row
`_買い物をする` = '购物' and `o_増築` = '扩建', and chinese_s_system has `d_cancel` = '取消', i.e. the
identifier after the escape is looked up verbatim and the official Chinese build already answers it
in Chinese. Translating those bracket contents would rename a key and silently break the branch.
No other escape is a key: `\p` is a text formatter the official rows use inside their own Chinese
values (hlog `"\p{a}在{a}的肠道里射精了……。"`, dialogue `<[\p舔],[逃跑]>`), so it stays prose.

An unknown tag name is an ERROR, not a skip: a check that guesses about markup it has never seen is
a check that hides residue.

Run:  python tools/check_residue.py
Exit code 1 means "do not publish".
"""
import glob
import io
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

KANA = re.compile(r"[぀-ヺ]")
STYLE = {"color", "size", "b", "alpha"}
COMMAND = {"sprite", "sm", "result", "goto", "branch", "loadoptions", "temp", "settemp",
           "sound", "mul", "quit", "wait"}
# Only these three escape families are looked up in the message tables. \p is a text formatter
# (the official hlog rows use it themselves: "\p{a}在{e}的肠道里射精了……。"), so a \p label is prose.
KEY_ESCAPE = re.compile(r"^\\(?:s|so|yd)_")


def visible_line(raw):
    """What Line.cs can show from one physical script line, or None."""
    idx = raw.find("--")
    if idx == 0:
        return None
    if idx > 0:
        raw = raw[:idx]
    if not raw or raw[0] in "*$@":
        return None
    return raw


_STYLE_RE = re.compile(r"<(color|size|alpha|b)\b[^>]*>(.*?)</\1>", re.I | re.S)


def strip_styles(text, unknown):
    """Replace <color=..>文</color> with 文, repeatedly, so nested style tags collapse.

    This pass exists because a choice tag legally contains style tags inside it:
    `<[什么也不做],[<color=red>夺走护身符</color>],*end,お守りを奪う@nothasitem^talisman>`.
    Without removing the inner '>' first, any scanner that finds a tag by its closing '>' stops
    halfway through the choice list and reads the goto targets as if they were text.
    """
    prev = None
    while prev != text:
        prev = text
        text = _STYLE_RE.sub(lambda m: m.group(2), text)
    # A <color=..> with no </color> on the same line is normal in these scripts: the official
    # files open the pair on one line and close it on the next, so the leftover tag is handled by
    # render()'s STYLE branch rather than flagged.
    return re.sub(r"</(color|size|alpha|b)>", "", text, flags=re.I)


def render(text, unknown):
    """What a player reads from a script line: prose plus non-key choice labels.

    Choice markup is `<[label],[label],target,target@cond^key^1>`. The bracketed parts render; the
    bare parts are goto targets and condition keys compared against save-data identifiers, so they
    stay Japanese by design and never appear on screen. A label that starts with a backslash is
    itself a table key.
    """
    text = strip_styles(text, unknown)
    out = []
    i = 0
    n = len(text)
    while i < n:
        if text[i] != "<":
            out.append(text[i])
            i += 1
            continue
        end = text.find(">", i)
        if end < 0:
            out.append(text[i:])
            break
        tag = text[i + 1:end]
        if tag.startswith("[") or ",[" in tag:
            for label in re.findall(r"\[([^\]]*)\]", tag):
                if KEY_ESCAPE.match(label):
                    continue
                out.append(render(label, unknown))
            i = end + 1
            continue
        name = re.split(r"[=:]", tag, maxsplit=1)[0].strip().lstrip("/")
        if name in COMMAND:
            i = end + 1
            continue
        if name in STYLE:
            close = text.find("</" + name, end)
            body_end = close if close >= 0 else n
            out.append(render(text[end + 1:body_end], unknown))
            i = body_end
            continue
        unknown.add(name)
        i = end + 1
    return "".join(out)


def main():
    problems = []
    unknown = set()
    scanned = 0

    for path in sorted(glob.glob(os.path.join(ROOT, "data", "dialogue", "*.txt"))):
        scanned += 1
        with io.open(path, encoding="utf-8") as f:
            for lineno, line in enumerate(f.read().split("\n"), 1):
                raw = line.rstrip("\r")
                if not KANA.search(raw):
                    continue
                v = visible_line(raw)
                if v is None:
                    continue
                shown = render(v, unknown)
                if KANA.search(shown):
                    problems.append("%s:%d: kana on screen: %r"
                                    % (os.path.relpath(path, ROOT).replace("\\", "/"),
                                       lineno, shown.strip()[:90]))

    tdir = os.path.join(ROOT, "data", "tables")
    for path in sorted(glob.glob(os.path.join(tdir, "*.json"))):
        scanned += 1
        with io.open(path, encoding="utf-8") as f:
            rows = json.load(f)["values"]
        for key, val in rows.items():
            if not isinstance(val, str) or not KANA.search(val):
                continue
            shown = "".join(render(l, unknown) for l in visible_lines(val))
            if KANA.search(shown):
                problems.append("data/tables/%s[%s]: kana on screen: %r"
                                % (os.path.basename(path)[:-5], key, shown.strip()[:90]))

    with io.open(os.path.join(ROOT, "data", "dll_literals.json"), encoding="utf-8") as f:
        lits = json.load(f)["rows"]
    scanned += 1
    for row in lits:
        if len(row["from"]) != len(row["to"]):
            problems.append("dll_literals: length changed %r -> %r (the #US heap is overwritten in "
                            "place, a length change corrupts the assembly)" % (row["from"], row["to"]))
        if KANA.search(row["to"]):
            problems.append("dll_literals: kana in replacement %r -> %r" % (row["from"], row["to"]))

    print("scanned %d data files" % scanned)
    if unknown:
        print("unclassified markup tags (add them to COMMAND or STYLE on purpose): %s"
              % ", ".join("<%s...>" % u for u in sorted(unknown)))
    if problems or unknown:
        print("\n".join(problems))
        print("BLOCKED: %d visible-kana problem(s), %d unclassified tag(s)" % (len(problems), len(unknown)))
        return 1
    print("clean: no Japanese kana in any text the renderer can put on screen")
    return 0


def visible_lines(text):
    """A table value is itself a mini-script (story rows hold whole choice lines), so reuse the
    line rule per newline."""
    for line in text.split("\n"):
        v = visible_line(line.rstrip("\r"))
        if v is not None:
            yield v


if __name__ == "__main__":
    sys.exit(main())

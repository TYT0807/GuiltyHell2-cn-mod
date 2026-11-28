r"""Gate: the interactive folder chooser must never pick a target the user did not agree to.

install.bat is what a player double-clicks, and `gh2mod._wizard` is the only code between that
double-click and a write into their game folder. Its promise is that every exit except an explicit
yes leaves the disk alone: q cancels, "n" at the confirmation cancels, a folder without
GuiltyHell2_alpha.exe is refused (whether typed in or listed and gone stale between the listing and
the keystroke), a number outside the list is refused, and an empty answer cancels rather than
defaulting to "install into whatever we found".

The Windows folder browser is stubbed out: this test runs unattended, and popping a modal dialog on
someone's screen is not what a test is for.

Run:  python tools/test_wizard.py
Exit code 1 means the chooser can be talked into the wrong target.
"""
import builtins
import io
import os
import shutil
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(REPO, "src"))

from gh2mod import __main__ as M            # noqa: E402
from gh2mod import detect                   # noqa: E402


class QuietLog(object):
    def __init__(self):
        self.lines = []

    def say(self, msg):
        self.lines.append(msg)

    def step(self, name):
        self.say("== " + name)

    def fail(self, msg):
        self.say("[X] " + msg)

    def ok(self, msg):
        self.say("[ok] " + msg)


def make_tree(tmp):
    """A folder that passes Game.looks_like_game, and one that only looks close."""
    game = os.path.join(tmp, "GuiltyHell2")
    os.makedirs(os.path.join(game, "GuiltyHell2_alpha_Data"))
    io.open(os.path.join(game, "GuiltyHell2_alpha.exe"), "wb").close()
    photos = os.path.join(tmp, "photos")
    os.makedirs(photos)
    return game, photos


def ask(answers, candidates, deep=(), tty=True, stale=False):
    """Drive _wizard with scripted keystrokes. Returns the Game root, None, or 'DIALOG'."""
    log = QuietLog()
    feed = iter(answers)
    real_stdin, real_input = sys.stdin, builtins.input
    real_cand = detect.candidates
    real_deep, real_dialog = detect.deep_candidates, M._pick_dialog
    real_probe = detect.probe

    class Stdin(object):
        def isatty(self):
            return tty

    def input_hook(prompt=""):
        log.say(prompt.strip())
        return next(feed)

    def stale_probe(root, gate=None):
        """The folder passed detection a moment ago and no longer holds the game."""
        info = real_probe(root, gate)
        info["ok"] = False
        return info

    detect.candidates = lambda extra=None: list(candidates)
    detect.deep_candidates = lambda: list(deep)
    M._pick_dialog = lambda *a, **k: "DIALOG"
    if stale:
        detect.probe = stale_probe
    sys.stdin = Stdin()
    builtins.input = input_hook
    try:
        out = M._wizard(log, {}, True)
    except StopIteration:
        out = "ASKED-TOO-MANY"
    finally:
        sys.stdin = real_stdin
        builtins.input = real_input
        detect.candidates, detect.deep_candidates = real_cand, real_deep
        detect.probe, M._pick_dialog = real_probe, real_dialog
    return out.root if hasattr(out, "root") else out, log


def main():
    tmp = tempfile.mkdtemp(prefix="gh2wiz-")
    game, photos = make_tree(tmp)
    failures = []

    def want(name, answers, exp, **kw):
        got, log = ask(answers, candidates=kw.get("candidates", []), deep=kw.get("deep", ()),
                        tty=kw.get("tty", True), stale=kw.get("stale", False))
        got = got if got in (None, "DIALOG", "ASKED-TOO-MANY") else os.path.normpath(got)
        exp = exp if exp in (None, "DIALOG") else os.path.normpath(exp)
        ok = got == exp
        print("  %-4s %-22s -> %s" % ("ok" if ok else "FAIL", name, got))
        if not ok:
            failures.append("%s: got %r want %r\n%s" % (name, got, exp, "\n".join(log.lines)))

    want("pick + yes", ["1", "y"], game, candidates=[game])
    want("pick + refuse", ["1", "n"], None, candidates=[game])
    want("quit", ["q"], None, candidates=[game])
    want("empty answer", [""], None, candidates=[game])
    want("bad index", ["9", "1", "y"], game, candidates=[game])
    want("type a non-game", ['"%s"' % photos, "1", "y"], game, candidates=[game])
    want("row went stale", ["1", "y", "q"], None, candidates=[game], stale=True)
    want("deep finds it", ["d", "1", "y"], game, deep=[game, photos])
    want("browse", ["b"], "DIALOG", candidates=[game])
    want("no console", [], "DIALOG", candidates=[game], tty=False)
    want("nothing found", ["q"], None)

    shutil.rmtree(tmp, ignore_errors=True)
    if failures:
        print("\n".join(failures))
        print("BLOCKED: the folder chooser can reach a target it should refuse")
        return 1
    print("ok: every path through the chooser needs an explicit yes")
    return 0


if __name__ == "__main__":
    sys.exit(main())

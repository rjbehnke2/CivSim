#!/usr/bin/env python3
"""Play a built Kleio from the command line, one move at a time (DESIGN.md 6.40, PlayerRemote.cs).

  tools/play.py build                         build a test copy (own name, settings and saves) from this checkout
  tools/play.py start [--session NAME] [--skin atlas|night|vase] [--size 1600x1000] [--save FILE.json]
  tools/play.py do "click New game" "look"    send moves, print the answers; stops at the first that fails
  tools/play.py log                           the player's log: errors and warnings
  tools/play.py stop                          close the game this tool started
  tools/play.py help                          the moves there are

Everything of a session is in Builds/qa/sessions/NAME: moves, answers, pictures (relative shot names land in shots/), saves, logs.
The window is never full screen. The player's own game, saves and settings are not touched.
"""
import argparse, json, os, shutil, signal, subprocess, sys, time
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
QA = os.path.join(ROOT, "Builds", "qa")
APP = os.path.join(QA, "Kleio.app", "Contents", "MacOS", "KleioQA")
SESSIONS = os.path.join(QA, "sessions")

def unity():
    if os.environ.get("UNITY"): return os.environ["UNITY"]
    with open(os.path.join(ROOT, "UnityProject/ProjectSettings/ProjectVersion.txt")) as f:
        version = f.readline().split()[-1]
    return f"/Applications/Unity/Hub/Editor/{version}/Unity.app/Contents/MacOS/Unity"

def build():
    os.makedirs(QA, exist_ok=True)
    log = os.path.join(QA, "build.log")
    code = subprocess.call([unity(), "-batchmode", "-nographics", "-quit", "-projectPath", os.path.join(ROOT, "UnityProject"),
        "-executeMethod", "CivSim.Editor.KleioBuild.BuildMac", "-kleioOut", QA, "-kleioName", "KleioQA", "-logFile", log], stdout=subprocess.DEVNULL)
    if code:
        with open(log, errors="replace") as f: print("".join(l for l in f if "error CS" in l or "[Kleio build]" in l))
        sys.exit(f"the build failed: {log}")
    print("built", os.path.join(QA, "Kleio.app"))

def folder(name): return os.path.join(SESSIONS, name)
def info(name):
    try:
        with open(os.path.join(folder(name), "session.json")) as f: return json.load(f)
    except FileNotFoundError: sys.exit(f"no session {name}: tools/play.py start --session {name}")
def alive(pid):
    out = subprocess.run(["ps", "-p", str(pid), "-o", "command="], capture_output=True, text=True).stdout
    return "KleioQA" in out  # never mistake another program for ours

def start(a):
    if not os.path.exists(APP): sys.exit("no build: tools/play.py build")
    d = folder(a.session)
    if os.path.isdir(d):
        if os.path.exists(os.path.join(d, "session.json")) and alive(info(a.session)["pid"]): sys.exit(f"session {a.session} is running")
        os.rename(d, d + time.strftime("-until-%Y%m%d-%H%M%S"))
    for s in ("in", "out", "shots", "saves"): os.makedirs(os.path.join(d, s))
    if a.save: shutil.copy(a.save, os.path.join(d, "saves", "kleio-save-20000101-000000.json"))
    w, h = a.size.split("x")
    p = subprocess.Popen([APP, "-kleioRemote", d, "-kleioSkin", a.skin, "-screen-fullscreen", "0", "-screen-width", w, "-screen-height", h,
        "-logFile", os.path.join(d, "player.log")], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)
    with open(os.path.join(d, "session.json"), "w") as f: json.dump({"pid": p.pid, "next": 1}, f)
    move(a.session, "wait 3", 90)

def move(name, line, patience=120):
    d, i = folder(name), info(name)
    n = i["next"]
    v = line.split(None, 1)
    if v and v[0] == "shot":
        path = v[1] if len(v) > 1 else f"{n}.png"
        line = "shot " + (path if os.path.isabs(path) else os.path.join(d, "shots", path))
    i["next"] = n + 1
    with open(os.path.join(d, "session.json"), "w") as f: json.dump(i, f)
    part = os.path.join(d, "in", f"{n}.part")
    with open(part, "w") as f: f.write(line)
    os.rename(part, os.path.join(d, "in", f"{n}.txt"))
    out, until = os.path.join(d, "out", f"{n}.txt"), time.time() + patience
    while not os.path.exists(out):
        if not alive(i["pid"]): sys.exit(f"THE GAME HAS DIED during: {line}\nsee {d}/player.log and {d}/saves/logs")
        if time.time() > until: sys.exit(f"NO ANSWER after {patience} s: the game hangs during: {line}\nsee {d}/saves/logs")
        time.sleep(0.05)
    with open(out) as f: text = f.read()
    print(text)
    return not text.startswith("FAILED")

def stop(name):
    i = info(name)
    if not alive(i["pid"]): print("not running"); return
    try: move(name, "quit", 20)
    except SystemExit as e: print(e)
    for _ in range(100):
        if not alive(i["pid"]): print("closed"); return
        time.sleep(0.1)
    os.kill(i["pid"], signal.SIGTERM); print("it did not close by itself: ended")

def log(name):
    with open(os.path.join(folder(name), "player.log"), errors="replace") as f:
        lines = [l.rstrip() for l in f if any(k in l for k in ("Exception", "Error", "error", "[CivSim viewer]", "Warning"))]
    print("\n".join(lines[-80:]) or "nothing")

def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    s = p.add_subparsers(dest="what", required=True)
    s.add_parser("build"); s.add_parser("help")
    for n in ("start", "do", "log", "stop"):
        q = s.add_parser(n); q.add_argument("--session", default="play")
        if n == "start": q.add_argument("--skin", default="atlas"); q.add_argument("--size", default="1600x1000"); q.add_argument("--save")
        if n == "do": q.add_argument("moves", nargs="+"); q.add_argument("--patience", type=float, default=120)
    a = p.parse_args()
    if a.what == "build": build()
    elif a.what == "help": print("moves: state | look [all] | lint | click TEXT|#name|@x,y | hover (same) | drag x1,y1 x2,y2 | scroll WHERE LINES | type #field TEXT\n       key Escape|Return|M|? | town NAME | wait SECONDS | run YEARS [MOST SECONDS] | shot NAME.png | quit\nTime stands still between moves; let it pass with wait or run.")
    elif a.what == "start": start(a)
    elif a.what == "do":
        for m in a.moves:
            if not move(a.session, m, a.patience): sys.exit(1)
    elif a.what == "log": log(a.session)
    else: stop(a.session)
main()

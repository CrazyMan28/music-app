#!/usr/bin/env python3
"""Drives the running MusicApp through the accessibility tree (AT-SPI), like a screen reader would.

Checks: the window appears, the Library lists the expected songs, one plays from the Library filter
(seen on MPRIS), Space pauses it (the keyboard shortcuts), Ctrl+M opens the mini player, and Settings
has the playback rows and the Discord switch. Screenshots go to --shots. Exits non-zero on failure.
Run by smoke-test.sh inside its private X server and D-Bus session.
"""
import argparse
import os
import subprocess
import sys
import time

import pyatspi

DISCORD_SWITCH = "Share what I'm listening to on Discord"
PLAYBACK_ROWS = ["Resume where I left off", "Normalize volume", "Pause when headphones are unplugged"]
MINI_PLAYER = "MusicApp mini player"
AI_ROW = "AI and models"
AI_SETUP = "Open AI settings"
SWITCH_ROLES = {"switch", "toggle button", "check box"}


def log(msg):
    print(f"smoke: {msg}", flush=True)


def walk(acc, depth=0, limit=60):
    """Every accessible under acc (depth-first), skipping dead references."""
    if acc is None or depth > limit:
        return
    yield acc
    try:
        n = acc.childCount
    except Exception:
        return
    for i in range(n):
        try:
            child = acc.getChildAtIndex(i)
        except Exception:
            continue
        yield from walk(child, depth + 1, limit)


def role(acc):
    try:
        return acc.getRoleName()
    except Exception:
        return "?"


def name(acc):
    try:
        return acc.name or ""
    except Exception:
        return ""


def wait_for(what, probe, timeout):
    deadline = time.time() + timeout
    while time.time() < deadline:
        found = probe()
        if found:
            return found
        time.sleep(0.25)
    raise SystemExit(f"smoke: FAIL timed out after {timeout}s waiting for {what}")


def find_app(pid):
    desktop = pyatspi.Registry.getDesktop(0)
    for i in range(desktop.childCount):
        app = desktop.getChildAtIndex(i)
        if app is None:
            continue
        try:
            if app.get_process_id() == pid or name(app) == "MusicApp":
                return app
        except Exception:
            continue
    return None


def window_titled(app, title):
    for acc in walk(app, limit=2):
        if role(acc) in ("frame", "window", "dialog") and name(acc) == title:
            return acc
    return None


def find_named(app, wanted, roles=None):
    return [a for a in walk(app) if name(a) == wanted and (roles is None or role(a) in roles)]


def keys(*args):
    """Types like a keyboard user. (GTK 4 reports accessible bounds relative to each parent and has
    no AT-SPI focus or actions for list rows, so the app's own shortcuts are the reliable way in.)"""
    for a in args:
        if a.startswith("text:"):
            subprocess.run(["xdotool", "type", "--delay", "30", a[5:]], check=True)
        else:
            subprocess.run(["xdotool", "key", a], check=True)
        time.sleep(0.4)


def screenshot(shots, file):
    if shots:
        subprocess.run(["import", "-window", "root", os.path.join(shots, file)], check=False)
        log(f"screenshot {file}")


def mpris(prop):
    out = subprocess.run(
        ["gdbus", "call", "--session", "--dest", "org.mpris.MediaPlayer2.musicapp", "--object-path",
         "/org/mpris/MediaPlayer2", "--method", "org.freedesktop.DBus.Properties.Get",
         "org.mpris.MediaPlayer2.Player", prop],
        capture_output=True, text=True)
    return out.stdout.strip() if out.returncode == 0 else ""


def dump(app):
    for acc in walk(app, limit=40):
        if name(acc):
            print(f"  [{role(acc)}] {name(acc)}", file=sys.stderr)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--pid", type=int, required=True)
    p.add_argument("--songs", nargs="+", required=True)
    p.add_argument("--shots", default="")
    p.add_argument("--timeout", type=int, default=90)
    a = p.parse_args()

    app = wait_for("MusicApp on the accessibility bus", lambda: find_app(a.pid), a.timeout)
    log(f"app found: {name(app)}")
    wait_for("the MusicApp window", lambda: window_titled(app, "MusicApp"), a.timeout)
    log("window is up")

    try:
        labels = wait_for(f"the songs {a.songs} in the Library",
                          lambda: all(find_named(app, s, {"label"}) for s in a.songs) and
                          [find_named(app, s, {"label"})[0] for s in a.songs], a.timeout)
    except SystemExit:
        dump(app)
        screenshot(a.shots, "failed-library.png")
        raise
    log(f"Library shows {len(labels)} songs: {', '.join(a.songs)}")
    screenshot(a.shots, "library.png")

    log(f"Ctrl+F, type '{a.songs[0]}', Enter: plays the first match")
    keys("ctrl+f", "text:" + a.songs[0])
    time.sleep(0.6)
    keys("Return")
    try:
        wait_for("the first song to play (MPRIS PlaybackStatus)", lambda: "Playing" in mpris("PlaybackStatus"), 20)
        meta = mpris("Metadata")
        if a.songs[0] not in meta:
            raise SystemExit(f"smoke: FAIL MPRIS metadata does not name '{a.songs[0]}': {meta}")
        log(f"playing '{a.songs[0]}' (seen on MPRIS)")
    except SystemExit:
        screenshot(a.shots, "failed-playback.png")
        raise
    screenshot(a.shots, "playing.png")

    log("Tab out of the filter, Space: pauses (the player's keyboard shortcuts)")
    keys("Tab", "space")
    try:
        wait_for("Space to pause (MPRIS PlaybackStatus)", lambda: "Paused" in mpris("PlaybackStatus"), 10)
    except SystemExit:
        screenshot(a.shots, "failed-space.png")
        raise
    log("paused by Space (seen on MPRIS)")
    keys("space")
    wait_for("Space to play again", lambda: "Playing" in mpris("PlaybackStatus"), 10)

    log("Ctrl+M opens the mini player")
    keys("ctrl+m")
    try:
        wait_for("the mini player window", lambda: window_titled(app, MINI_PLAYER), 10)
    except SystemExit:
        dump(app)
        screenshot(a.shots, "failed-mini-player.png")
        raise
    screenshot(a.shots, "mini-player.png")
    keys("ctrl+m")
    wait_for("the mini player to close", lambda: not window_titled(app, MINI_PLAYER), 10)

    if not [acc for acc in find_named(app, "Settings") if role(acc) == "label"]:
        dump(app)
        raise SystemExit("smoke: FAIL no Settings entry in the sidebar")
    log("Ctrl+, opens Settings")
    keys("ctrl+comma")
    try:
        switch = wait_for("the Discord switch in Settings",
                          lambda: [acc for acc in find_named(app, DISCORD_SWITCH) if role(acc) in SWITCH_ROLES
                                   or "switch" in role(acc)], 20)
    except SystemExit:
        dump(app)
        screenshot(a.shots, "failed-settings.png")
        raise
    log(f"Settings has the Discord switch ([{role(switch[0])}] {DISCORD_SWITCH})")
    missing = [r for r in PLAYBACK_ROWS if not find_named(app, r)]
    if missing:
        dump(app)
        screenshot(a.shots, "failed-settings.png")
        raise SystemExit(f"smoke: FAIL Settings has no {missing}")
    log(f"Settings has the playback rows: {', '.join(PLAYBACK_ROWS)}")
    screenshot(a.shots, "settings.png")

    log("Settings lists AI and models")
    wait_for("the AI and models row", lambda: find_named(app, AI_ROW), 10)

    if not find_named(app, "Phone sync"):
        dump(app)
        raise SystemExit("smoke: FAIL the sidebar has no Phone sync")
    log("the sidebar has Phone sync")

    log("Ctrl+Shift+A opens Ask AI: without a key it says how to set the AI up")
    keys("ctrl+shift+a")
    try:
        wait_for("Ask AI's views and the set-up message",
                 lambda: find_named(app, "Name that song") and find_named(app, AI_SETUP), 10)
    except SystemExit:
        dump(app)
        screenshot(a.shots, "failed-ask-ai.png")
        raise
    log(f"Ask AI shows '{AI_SETUP}'")
    screenshot(a.shots, "ask-ai.png")
    log("PASS")


if __name__ == "__main__":
    main()

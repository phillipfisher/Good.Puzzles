#!/usr/bin/env python3
"""Plays the real app on a new simulator and captures it. No mockups and no hooks in the app.

The session setup follows GoodPixel's capture tool. Every screen is checked by its accessibility IDs before the picture.
"""
import datetime
import hashlib
import http.client
import json
import math
import os
from pathlib import Path
import re
import subprocess
import time
import urllib.error
import urllib.request
import xml.etree.ElementTree as ET

from PIL import Image

ROOT = Path(__file__).resolve().parents[3]
OUT = Path(os.environ["CAPTURE_DIR"])
RAW = OUT / "raw"
DEVICE = os.environ["CAPTURE_DEVICE"]
BUNDLE = os.environ["APP_BUNDLE_ID"]
APP = ROOT / "src/Good.Puzzles.App/bin/Release/net11.0-ios/iossimulator-arm64/Good.Puzzles.App.app"
URL = "http://127.0.0.1:4723"
# The 6.9-inch and 13-inch classes the App Store asks for, in order of preference, with their real portrait sizes.
CLASSES = {"iphone": (("iPhone 17 Pro Max", "iPhone 16 Pro Max"), {(1320, 2868)}),
           "ipad-13": (("iPad Air 13-inch (M4)", "iPad Pro 13-inch (M5)", "iPad Pro 13-inch (M4)"), {(2064, 2752), (2048, 2732)})}
SESSION = UDID = SERVER = None
shots = []


def sim(*args, timeout=300):
    return subprocess.check_output(["xcrun", "simctl", *args], text=True, timeout=timeout).strip()


def request(method, path, body=None, timeout=180):
    req = urllib.request.Request(URL + path, data=json.dumps(body).encode() if body is not None else None, method=method,
                                 headers={"Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as response:
            return json.load(response)["value"]
    except urllib.error.HTTPError as exc:
        raise RuntimeError(exc.read().decode()[:2000]) from exc


def wd(method, path, body=None):
    return request(method, f"/session/{SESSION}{path}", body)


def find(name, timeout=20, required=True):
    """The last one on screen, because a page below may still have the same button."""
    deadline = time.monotonic() + timeout
    while True:
        items = wd("POST", "/elements", {"using": "accessibility id", "value": name})
        if items:
            return next(iter(items[-1].values()))
        if time.monotonic() >= deadline:
            if required:
                raise RuntimeError("Not on screen: " + name)
            return None
        time.sleep(.3)


def tap(name, **options):
    r = wd("GET", f"/element/{find(name, **options)}/rect")
    wd("POST", "/execute/sync", {"script": "mobile: tap", "args": [{"x": r["x"] + r["width"] / 2, "y": r["y"] + r["height"] / 2}]})
    time.sleep(.5)


def shot(identifier, *expected):
    for name in expected:
        find(name)
    time.sleep(1)  # Lets the last movement finish; what is shown was checked above.
    path = RAW / f"{identifier}.png"
    sim("io", UDID, "screenshot", "--type=png", str(path))
    with Image.open(path) as image:
        size = image.size
        colors = image.convert("RGB").resize((64, 64)).getcolors(4096)
    if size not in CLASSES[DEVICE][1]:
        raise RuntimeError(f"Unexpected screenshot size {size}")
    if len(colors) < 8:
        raise RuntimeError(f"{identifier} is empty")
    shots.append({"id": identifier, "raw": f"raw/{path.name}", "width": size[0], "height": size[1], "orientation": "portrait",
                  "sha256": hashlib.sha256(path.read_bytes()).hexdigest()})
    print("Captured", identifier, flush=True)


def on_screen(name):
    """Scrolls down until the element lies inside the window."""
    height = wd("GET", "/window/rect")["height"]
    for _ in range(6):
        element = find(name, timeout=3, required=False)
        if element:
            r = wd("GET", f"/element/{element}/rect")
            if r["height"] > 0 and r["y"] + r["height"] / 2 < height - 40:
                return
        wd("POST", "/execute/sync", {"script": "mobile: swipe", "args": [{"direction": "up", "velocity": 600}]})
        time.sleep(1)
    raise RuntimeError("Could not scroll to " + name)


def status():
    return wd("GET", f"/element/{find('status')}/attribute/label") or ""


def go_home():
    for _ in range(6):
        if find("sliding", timeout=1, required=False):
            return
        tap("button-Back", timeout=5)
    find("sliding")


def open_puzzle(mode, picture, size):
    """Starts a puzzle the way a player does, from the menu."""
    tap(mode)
    if picture:
        on_screen("picture-" + picture)
        tap("picture-" + picture)
    else:
        tap("tab-numbers")
    on_screen("size-" + size)
    tap("size-" + size)
    on_screen("play")
    tap("play")
    # Only asked when a puzzle of the same kind was already started.
    if not find("status", timeout=8, required=False):
        tap("sheet-yes")
    find("status")
    time.sleep(1.5)


def board():
    """The tiles as a screen reader hears them. 0 is the empty place."""
    tiles = []
    while True:
        element = find(f"cell-{len(tiles)}", timeout=5 if not tiles else .1, required=False)
        if not element:
            return tuple(tiles)
        tile = re.match(r"Tile (\d+)", wd("GET", f"/element/{element}/attribute/label") or "")
        tiles.append(int(tile[1]) if tile else 0)


def neighbors(cell, size):
    row, column = divmod(cell, size)
    return [r * size + c for r, c in ((row - 1, column), (row + 1, column), (row, column - 1), (row, column + 1)) if 0 <= r < size and 0 <= c < size]


def solution(start):
    """The cells to tap, by trying everything. Only for the smallest board."""
    size = math.isqrt(len(start))
    goal = (*range(1, len(start)), 0)
    known, waiting = {start: ()}, [start]
    for tiles in waiting:
        if tiles == goal:
            return known[tiles]
        blank = tiles.index(0)
        for cell in neighbors(blank, size):
            moved = list(tiles)
            moved[blank], moved[cell] = moved[cell], 0
            if tuple(moved) not in known:
                known[tuple(moved)] = (*known[tiles], cell)
                waiting.append(tuple(moved))
    raise RuntimeError(f"No solution for {start}")


def slide_some(count):
    """A few real moves that do not go back and forth."""
    last = None
    for _ in range(count):
        tiles = board()
        blank = tiles.index(0)
        cell = next(c for c in neighbors(blank, math.isqrt(len(tiles))) if c != last)
        tap(f"cell-{cell}")
        last = blank


def join(piece, count):
    """Joins pieces with the buttons for players who do not drag: the app says how far it is to a place that fits."""
    tap("button-Settings")
    tap("find")
    on_screen(f"piece-{piece}")
    tap(f"piece-{piece}")
    find("button-Place")
    for _ in range(count):
        for _ in range(40):
            text = status()
            if "Choose Place" in text:
                break
            way = re.search(r"\d+ (left|right|up|down)", text)
            if not way:
                raise RuntimeError("Unexpected status: " + text)
            tap("button-" + way[1].capitalize())
        else:
            raise RuntimeError("The piece never came close enough")
        tap("button-Place")
    tap("button-Close")


def home():
    shot("home", "sliding", "jigsaw", "settings")


def image_gallery():
    tap("jigsaw")
    shot("image-gallery", "chip-all", "picture-coral-reef", "picture-happy-duck")


def setup():
    tap("jigsaw")
    on_screen("picture-kitten-wagon")
    tap("picture-kitten-wagon")
    shot("setup", "size-Easy", "size-Master")


def sliding_picture():
    open_puzzle("sliding", "happy-duck", "Easy")
    slide_some(4)
    shot("sliding-picture", "cell-0", "cell-8", "status")


def sliding_number():
    open_puzzle("sliding", None, "Medium")
    slide_some(4)
    shot("sliding-number", "cell-0", "cell-15", "status")


def jigsaw():
    open_puzzle("jigsaw", "coral-reef", "Medium")
    join(1, 5)
    join(9, 4)
    joined = re.match(r"(\d+) of 30 joined", status())
    if not joined or int(joined[1]) < 6:
        raise RuntimeError("Too few pieces joined: " + status())
    tap("button-Fit")
    shot("jigsaw-in-progress", "button-Shake", "button-Edges", "status")
    tap("button-BoxTop")
    shot("box-top", "button-BoxTop", "status")
    tap("button-BoxTop")
    if status() != joined.string:
        raise RuntimeError("The Box Top changed the puzzle: " + status())


def complete():
    open_puzzle("sliding", "coral-reef", "Beginner")
    for cell in solution(board()):
        tap(f"cell-{cell}")
    find("again")
    # The first solved puzzle earns a frame, shown after a moment.
    tap("maybe-later", timeout=10)
    shot("complete", "again", "change", "library")


# One step may capture more than one screen.
STORY = (("home", home), ("image-gallery", image_gallery), ("setup", setup), ("sliding-picture", sliding_picture), ("sliding-number", sliding_number),
         ("jigsaw-in-progress", jigsaw), ("complete", complete))


def story():
    """Every screen on its own, so that one run shows everything that is wrong. Any failure still fails the run."""
    failed = []
    find("sliding", timeout=90)
    for identifier, step in STORY:
        try:
            go_home()
            step()
        except (RuntimeError, OSError, subprocess.SubprocessError) as exc:
            failed.append(identifier)
            print(f"::error::{identifier}: {str(exc)[:500]}", flush=True)
            evidence(identifier)
            subprocess.run(["xcrun", "simctl", "terminate", UDID, BUNDLE], check=False, timeout=60)
            sim("launch", UDID, BUNDLE)
            find("sliding", timeout=90)
    if failed:
        raise RuntimeError("Incomplete capture: " + ", ".join(failed))


def evidence(identifier):
    """Diagnostics only. Without capture.json the workflow fails."""
    try:
        if UDID:
            sim("io", UDID, "screenshot", str(OUT / f"failure-{identifier}.png"), timeout=60)
        if SESSION:
            (OUT / f"failure-{identifier}.xml").write_text(wd("GET", "/source"), encoding="utf-8")
    except (RuntimeError, OSError, subprocess.SubprocessError) as exc:
        print("No evidence:", exc, flush=True)


def create_simulator():
    global UDID
    names, _ = CLASSES[DEVICE]
    runtimes = [r for r in json.loads(sim("list", "runtimes", "-j"))["runtimes"] if r.get("isAvailable") and ".iOS-" in r["identifier"]]
    runtimes.sort(key=lambda r: tuple(map(int, r["version"].split("."))), reverse=True)
    types = json.loads(sim("list", "devicetypes", "-j"))["devicetypes"]
    wanted = [t for name in names for t in types if t["name"] == name]
    (OUT / "simulators.json").write_text(json.dumps({"runtimes": [r["version"] for r in runtimes], "types": [t["name"] for t in wanted]}, indent=2))
    for runtime in runtimes:
        for device in wanted:
            try:
                UDID = sim("create", "Good Puzzles Capture", device["identifier"], runtime["identifier"])
            except subprocess.CalledProcessError:
                continue
            print("Simulator:", device["name"], runtime["version"], flush=True)
            return device["name"], device.get("modelIdentifier"), runtime["version"]
    raise RuntimeError(f"No simulator for {DEVICE}. Runtimes: {[r['version'] for r in runtimes]}, types: {[t['name'] for t in wanted]}")


def start(name, version):
    global SERVER, SESSION
    sim("boot", UDID)
    sim("bootstatus", UDID, "-b", timeout=900)
    if not APP.is_dir():
        raise RuntimeError(f"Simulator build not found: {APP}")
    # A new simulator is busy after booting and once did not install within five minutes.
    for attempt in range(2):
        try:
            sim("install", UDID, str(APP), timeout=900)
            break
        except subprocess.SubprocessError:
            if attempt:
                raise
            print("::warning::The simulator did not install the app; trying again", flush=True)
    SERVER = subprocess.Popen([os.environ["APPIUM_BIN"], "--address", "127.0.0.1", "--port", "4723"],
                              stdout=(OUT / "appium.log").open("w"), stderr=subprocess.STDOUT)
    # Usually seconds, but a new simulator can keep the runner busy for minutes.
    deadline = time.monotonic() + 300
    while True:
        try:
            request("GET", "/status", timeout=30)
            break
        except OSError:
            if SERVER.poll() is not None or time.monotonic() > deadline:
                raise RuntimeError("Appium did not start") from None
            time.sleep(1)
    # Without a window and without touching the booted simulator. The first session also builds WebDriverAgent.
    capabilities = {"platformName": "iOS", "appium:automationName": "XCUITest", "appium:udid": UDID, "appium:bundleId": BUNDLE,
                    "appium:noReset": True, "appium:platformVersion": version, "appium:deviceName": name, "appium:isHeadless": True,
                    "appium:orientation": "PORTRAIT", "appium:skipSyncUiDialogTranslation": True, "appium:newCommandTimeout": 300,
                    "appium:wdaLaunchTimeout": 300000, "appium:wdaConnectionTimeout": 180000, "appium:waitForIdleTimeout": 1}
    for attempt in range(3):
        try:
            SESSION = request("POST", "/session", {"capabilities": {"alwaysMatch": capabilities, "firstMatch": [{}]}}, timeout=900)["sessionId"]
            break
        except (OSError, http.client.HTTPException, RuntimeError) as exc:
            print(f"::warning::Appium session attempt {attempt + 1} failed: {str(exc)[:500]}", flush=True)
            time.sleep(10)
    else:
        raise RuntimeError("No Appium session")
    # Only now, because a new simulator is busy for minutes after booting and once never answered.
    for arguments in (("ui", UDID, "appearance", "light"),
                      ("status_bar", UDID, "override", "--time", "9:41", "--dataNetwork", "wifi", "--wifiMode", "active", "--wifiBars", "3",
                       "--batteryState", "charged", "--batteryLevel", "100")):
        for attempt in range(3):
            try:
                sim(*arguments, timeout=60)
                break
            except subprocess.SubprocessError:
                print(f"::warning::simctl {arguments[0]} did not answer", flush=True)
        else:
            raise RuntimeError(f"simctl {arguments[0]} never answered")


def main():
    RAW.mkdir(parents=True, exist_ok=True)
    try:
        name, model, version = create_simulator()
        start(name, version)
        story()
        project = ET.parse(ROOT / "src/Good.Puzzles.App/Good.Puzzles.App.csproj").getroot()
        report = {"app": "good-puzzles", "sourceSha": subprocess.check_output(["git", "rev-parse", "HEAD"], text=True, cwd=ROOT).strip(),
                  "version": project.findtext("./PropertyGroup/ApplicationDisplayVersion"), "device": name, "model": model, "runtime": version,
                  "class": DEVICE, "locale": "en-US", "appearance": "light", "build": "Release, iossimulator-arm64",
                  "capturedAt": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"), "screens": shots}
        (OUT / "capture.json").write_text(json.dumps(report, indent=2) + "\n")
    except BaseException:
        evidence("last")
        raise
    finally:
        if SESSION:
            try:
                request("DELETE", "/session/" + SESSION, timeout=20)
            except (RuntimeError, OSError):
                pass
        if SERVER:
            SERVER.terminate()
        if UDID:
            subprocess.run(["xcrun", "simctl", "shutdown", UDID], check=False)
            subprocess.run(["xcrun", "simctl", "delete", UDID], check=False)


if __name__ == "__main__":
    main()

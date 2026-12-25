#!/usr/bin/env python3
"""Version, identity, IPA and delivery checks of the TestFlight upload."""
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import shutil
import subprocess
import sys
import time
import zipfile
import xml.etree.ElementTree as ET

import listing

PROJECT = listing.ROOT / "src/Good.Puzzles.App/Good.Puzzles.App.csproj"
PUBLISH = listing.ROOT / "src/Good.Puzzles.App/bin/Release/net11.0-ios/ios-arm64/publish"
IPA = listing.ROOT / "artifacts/ios/GoodPuzzles.ipa"
APP = {"appId": None}


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def source_identity():
    root = ET.parse(PROJECT).getroot()
    ids = [e.text for e in root.iterfind("./PropertyGroup/ApplicationId") if "'ios'" in e.get("Condition", "")]
    require(ids == [os.environ["APP_BUNDLE_ID"]] == [listing.BUNDLE_ID], "The iOS bundle ID differs between the project and the release scripts.")
    version = root.findtext("./PropertyGroup/ApplicationDisplayVersion")
    require(version and re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version), "ApplicationDisplayVersion must be three numeric components.")
    entitlements = plistlib.loads((PROJECT.parent / "Platforms/iOS/Entitlements.plist").read_bytes())
    require(entitlements.get("com.apple.security.application-groups") == [os.environ["APP_GROUP_ID"]], "Unexpected App Group in the source.")
    return version


def app_filter():
    path = listing.META_PATH
    return json.loads(path.read_text(encoding="utf-8")) if path.is_file() else APP


def builds(api, app, version=None):
    parameters = {"filter[app]": app["id"], "sort": "-uploadedDate"}
    if version:
        parameters["filter[version]"] = version
    return api.list("/v1/builds", **parameters)


def next_build(existing, run, attempt):
    """One integer above every build Apple has, and at least the run number. The attempt keeps re-runs apart."""
    require(run >= 1 and 1 <= attempt <= 99, "Unexpected run or attempt.")
    highest = max((int(v.split(".")[0]) for v in existing if re.fullmatch(r"\d+(\.\d+){0,2}", v)), default=0)
    major = max(run, highest + 1)
    require(major <= 9999, "Build-number range exhausted; update versioning deliberately.")
    return f"{major}.{attempt}"


def choose_version(target):
    version = source_identity()
    with listing.connect() as api:
        app = listing.find_app(api, app_filter())
        existing = [b["attributes"]["version"] for b in builds(api, app)]
    build = next_build(existing, int(os.environ["GITHUB_RUN_NUMBER"]), int(os.environ["GITHUB_RUN_ATTEMPT"]))
    Path(target).write_text(f"export APP_VERSION={version}\nexport APP_BUILD_NUMBER={build}\n", encoding="utf-8")
    print(f"Good Puzzles {version} ({build}) for app {app['id']}")


def staged_content():
    root = PROJECT.parent / "Resources/Raw"
    return {f.relative_to(root).as_posix(): f.read_bytes() for f in root.rglob("*") if f.is_file()}


def check_content(read):
    """The packaged puzzles and pictures must be the reviewed bytes, or the app refuses them."""
    staged = staged_content()
    require(any(n.endswith(".png") for n in staged) and any(n.endswith(".goodpuzzle") for n in staged), "No staged content to compare with.")
    changed = []
    for name, content in staged.items():
        try:
            if read(name) != content:
                changed.append(name)
        except (KeyError, FileNotFoundError):
            changed.append(name + " (missing)")
    require(not changed, "The build changed the reviewed content: " + ", ".join(sorted(changed)[:5]))
    print(f"All {len(staged)} content files are the reviewed ones.")


def verify_app(path):
    check_content(lambda name: (Path(path) / name).read_bytes())


def verify_ipa():
    candidates = list(PUBLISH.glob("*.ipa"))
    require(len(candidates) == 1, f"Expected exactly one IPA in {PUBLISH}; found {len(candidates)}.")
    IPA.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(candidates[0], IPA)
    with zipfile.ZipFile(IPA) as archive:
        names = archive.namelist()
        infos = [n for n in names if n.startswith("Payload/") and n.endswith(".app/Info.plist") and n.count("/") == 2]
        require(len(infos) == 1, "Could not identify a single root app inside the IPA.")
        app_path = infos[0].removesuffix("/Info.plist")
        info = plistlib.loads(archive.read(infos[0]))
        for key, expected in (("CFBundleIdentifier", os.environ["APP_BUNDLE_ID"]),
                              ("CFBundleShortVersionString", os.environ["APP_VERSION"]),
                              ("CFBundleVersion", os.environ["APP_BUILD_NUMBER"])):
            require(info.get(key) == expected, f"IPA {key} is {info.get(key)!r}, expected {expected!r}.")
        require(app_path + "/embedded.mobileprovision" in names and "iPhoneOS" in info.get("CFBundleSupportedPlatforms", []),
                "IPA is not a signed iOS device build.")
        require(app_path + "/PrivacyInfo.xcprivacy" in names, "The privacy manifest is missing.")
        privacy = plistlib.loads(archive.read(app_path + "/PrivacyInfo.xcprivacy"))
        require(privacy.get("NSPrivacyTracking") is False and not privacy.get("NSPrivacyCollectedDataTypes"), "The privacy manifest does not say what the app does.")
        check_content(lambda name: archive.read(f"{app_path}/{name}"))
        require(not any(n.endswith((".py", ".pyc")) or "/.git" in n for n in names), "Authoring files must not ship.")

    expanded = Path(os.environ["RUNNER_TEMP"]) / "goodpuzzles-ipa-check"
    shutil.rmtree(expanded, ignore_errors=True)
    subprocess.run(["ditto", "-x", "-k", str(IPA), str(expanded)], check=True)
    app = expanded / app_path
    subprocess.run(["codesign", "--verify", "--deep", "--strict", str(app)], check=True)
    profile = plistlib.loads(subprocess.check_output(["security", "cms", "-D", "-i", str(app / "embedded.mobileprovision")]))
    require(profile["UUID"] == os.environ["PROFILE_UUID"], "IPA embedded an unexpected provisioning profile.")
    signed = plistlib.loads(subprocess.check_output(["codesign", "-d", "--entitlements", "-", "--xml", str(app)]))
    require(signed.get("application-identifier") == f"{os.environ['APPLE_TEAM_ID']}.{os.environ['APP_BUNDLE_ID']}", "Signed for another app.")
    require(signed.get("get-task-allow") in (None, False), "The app is signed for debugging.")
    require(os.environ["APP_GROUP_ID"] in signed.get("com.apple.security.application-groups", []),
            "The signed app lacks the App Group, so it could not share players with Good Family.")
    shutil.rmtree(expanded)
    print(f"Verified signed {info['CFBundleIdentifier']} {info['CFBundleShortVersionString']} ({info['CFBundleVersion']}).")


def receipt():
    path = Path(os.environ["SIGNING_DIR"]) / "receipt.json"
    text = path.read_text(encoding="utf-8", errors="replace") if path.is_file() else ""
    start = text.find("{")
    try:
        return json.JSONDecoder().raw_decode(text[start:])[0] if start >= 0 else {}
    except ValueError:
        return {}


def upload_errors():
    errors = receipt().get("product-errors", [])
    for error in errors:
        print("::error::" + " ".join(str(error.get("message", "Unknown upload error")).split())[:500])
    if not errors:
        print("::error::altool failed without a readable reason.")


def delivery():
    answer = receipt()
    require(answer.get("success-message") and not answer.get("product-errors"), "App Store Connect did not confirm the upload.")
    identifier = re.search(r"[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}", json.dumps(answer))
    version, build = os.environ["APP_VERSION"], os.environ["APP_BUILD_NUMBER"]
    status = "accepted, not listed yet"
    with listing.connect() as api:
        app = listing.find_app(api, app_filter())
        # Apple lists a build a few minutes after it accepted it. Not waiting longer: the upload itself is confirmed.
        for _ in range(20):
            found = [b for b in builds(api, app, build) if b["attributes"]["version"] == build]
            if found:
                status = found[0]["attributes"]["processingState"]
                if status != "PROCESSING":
                    break
            time.sleep(30)
    require(status not in ("FAILED", "INVALID"), f"Apple rejected the build while processing: {status}")
    report = {"app": "good-puzzles", "sourceSha": os.environ["GITHUB_SHA"], "version": version, "build": build,
              "bundleId": os.environ["APP_BUNDLE_ID"], "appId": app["id"], "ipaSha256": hashlib.sha256(IPA.read_bytes()).hexdigest(),
              "upload": "accepted", "receipt": identifier.group(0) if identifier else None, "processing": status,
              "submittedForReview": False}
    (IPA.parent / "delivery.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    summary = (f"## Good Puzzles iOS delivery\n- Version {version}, build {build}\n- App Store Connect accepted the upload; processing: {status}\n"
               "- Testers are assigned in App Store Connect. Nothing was submitted for review or released.\n")
    if os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as f:
            f.write(summary)
    print(summary)


if __name__ == "__main__":
    commands = {"check-source": source_identity, "version": lambda: choose_version(sys.argv[2]), "verify-ipa": verify_ipa,
                "verify-app": lambda: verify_app(sys.argv[2]),
                "upload-errors": upload_errors, "delivery": delivery}
    try:
        commands[sys.argv[1]]()
    except (ValueError, RuntimeError, OSError, KeyError, subprocess.CalledProcessError) as e:
        raise SystemExit(f"Release check failed: {e}") from None

"""Tests of the release adapters without a network, a Mac or credentials."""
import copy
import hashlib
import io
import json
import os
from pathlib import Path
import struct
import sys
import tempfile
import unittest
import zlib
from contextlib import redirect_stdout
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import listing  # noqa: E402
import release  # noqa: E402
import screenshots  # noqa: E402

ROOT = listing.ROOT
CONFIG = json.loads(listing.META_PATH.read_text(encoding="utf-8"))


class FakeApple:
    """Enough of App Store Connect to notice every write."""

    def __init__(self, bundle=listing.BUNDLE_ID, versions=(("1.0.0", "PREPARE_FOR_SUBMISSION"),), apps=1):
        self.writes = []
        self.items = {f"/v1/apps/{7000001 + i}": {"type": "apps", "id": str(7000001 + i), "attributes": {"bundleId": bundle}} for i in range(apps)}
        self.apps = list(self.items.values())
        self.versions = [self.add("appStoreVersions", f"v{i}", platform="IOS", versionString=v, appVersionState=s, copyright="old") for i, (v, s) in enumerate(versions)]
        self.loc = self.add("appStoreVersionLocalizations", "l", locale="en-US", description="old")
        self.info = self.add("appInfos", "i", state="PREPARE_FOR_SUBMISSION")
        self.info_loc = self.add("appInfoLocalizations", "il", locale="en-US", name="old")
        self.lose_writes = False

    def add(self, kind, identifier, **attributes):
        item = {"type": kind, "id": identifier, "attributes": attributes}
        self.items[f"/v1/{kind}/{identifier}"] = item
        return item

    def list(self, path, **params):
        if path == "/v1/apps":
            return self.apps
        if path.endswith("/appStoreVersions"):
            wanted = params.get("filter[versionString]")
            return [v for v in self.versions if wanted in (None, v["attributes"]["versionString"])]
        return {"appStoreVersionLocalizations": [self.loc], "appInfos": [self.info], "appInfoLocalizations": [self.info_loc]}[path.rsplit("/", 1)[1]]

    def request(self, method, path, payload=None):
        if method == "GET":
            return {"data": self.items[path]}
        self.writes.append((method, path, payload))
        if method == "PATCH" and not self.lose_writes:
            self.items[path] = {**self.items[path], "attributes": {**self.items[path]["attributes"], **payload["data"]["attributes"]}}
        if method == "POST":
            attributes = payload["data"]["attributes"]
            self.versions.append(self.add("appStoreVersions", "new", appVersionState="PREPARE_FOR_SUBMISSION", **attributes))
        return {}


def config(**changes):
    return {**copy.deepcopy(CONFIG), "appId": "7000001", **changes}


def run(api, data, apply):
    out = io.StringIO()
    with redirect_stdout(out):
        listing.sync(api, data, apply)
    return out.getvalue()


class ListingTests(unittest.TestCase):
    def test_the_checked_in_listing_is_valid_and_matches_the_app(self):
        listing.validate(CONFIG)
        self.assertEqual(CONFIG["version"], listing.project_version())
        self.assertEqual("com.phillipfisher.goodpuzzles", CONFIG["bundleId"])

    def test_a_preview_shows_differences_and_writes_nothing(self):
        api = FakeApple()
        output = run(api, config(), False)
        self.assertEqual([], api.writes)
        self.assertIn("appStoreVersionLocalizations.description", output)
        self.assertIn("Preview only", output)

    def test_apply_reads_back_and_a_second_run_changes_nothing(self):
        api = FakeApple()
        run(api, config(), True)
        self.assertEqual({"PATCH"}, {w[0] for w in api.writes})
        self.assertEqual({"appStoreVersions", "appStoreVersionLocalizations", "appInfoLocalizations"}, {w[2]["data"]["type"] for w in api.writes})

    def test_a_lost_write_is_noticed(self):
        api = FakeApple()
        api.lose_writes = True
        with self.assertRaisesRegex(RuntimeError, "Read-back"):
            run(api, config(), True)

    def test_other_or_ambiguous_apps_are_refused(self):
        for api in (FakeApple(bundle="com.phillipfisher.goodpixel"), FakeApple(apps=0), FakeApple(apps=2)):
            with self.assertRaises(ValueError):
                run(api, config(), True)
            self.assertEqual([], api.writes)
        with self.assertRaisesRegex(ValueError, "identity mismatch"):
            run(FakeApple(), config(appId="7999999"), True)

    def test_an_unconfirmed_app_id_allows_only_a_preview(self):
        self.assertIn('"appId": "7000001"', run(FakeApple(), config(appId=None), False))
        api = FakeApple()
        with self.assertRaises(ValueError):
            run(api, config(appId=None), True)
        self.assertEqual([], api.writes)

    def test_live_or_reviewed_versions_are_not_touched(self):
        for state in ("READY_FOR_SALE", "IN_REVIEW", "WAITING_FOR_REVIEW"):
            api = FakeApple(versions=(("1.0.0", state),))
            with self.assertRaises(ValueError):
                run(api, config(), True)
            self.assertEqual([], api.writes)

    def test_a_new_version_needs_apply_and_is_released_by_hand(self):
        api = FakeApple(versions=(("0.9.0", "READY_FOR_SALE"),))
        self.assertIn("would create", run(api, config(), False))
        self.assertEqual([], api.writes)
        run(api, config(), True)
        self.assertEqual("MANUAL", api.writes[0][2]["data"]["attributes"]["releaseType"])

    def test_a_version_in_progress_is_not_doubled(self):
        api = FakeApple(versions=(("0.9.0", "PREPARE_FOR_SUBMISSION"),))
        with self.assertRaisesRegex(ValueError, "already in progress"):
            run(api, config(), True)

    def test_the_first_version_of_apple_is_renamed(self):
        api = FakeApple(versions=(("1.0", "PREPARE_FOR_SUBMISSION"),))
        self.assertIn('Apple: "1.0"', run(api, config(), False))
        self.assertEqual([], api.writes)
        run(api, config(), True)
        self.assertEqual({"PATCH"}, {w[0] for w in api.writes})
        self.assertEqual("1.0.0", api.items["/v1/appStoreVersions/v0"]["attributes"]["versionString"])

    def test_bad_listings_are_refused(self):
        for section, name, value in (("versionMetadata", "description", "x" * 4001), ("versionMetadata", "supportUrl", "http://example.com"),
                                     ("versionMetadata", "price", "1"), ("appMetadata", "name", "x" * 31), ("versionMetadata", "keywords", "a, b")):
            data = config()
            data[section][name] = value
            with self.assertRaises(ValueError, msg=name):
                listing.validate(data)
        for changes in ({"bundleId": "com.example"}, {"appId": 7000001}, {"locale": "de-DE"}, {"version": "next"}):
            with self.assertRaises(ValueError):
                listing.validate(config(**changes))


def png(width, height, color_type=2):
    header = struct.pack(">IIBBBBB", width, height, 8, color_type, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + struct.pack(">I", 13) + b"IHDR" + header + struct.pack(">I", zlib.crc32(b"IHDR" + header))


class ScreenshotTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.files = {"iphone/01.png": png(1320, 2868), "ipad/01.png": png(2064, 2752)}

    def write(self, **changes):
        for name, content in self.files.items():
            path = self.root / "assets" / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(content)
        record = {"version": "1.0.0", "sourceSha": "a" * 40, "run": "1", "reviewedBy": "owner",
                  "files": {n: hashlib.sha256(c).hexdigest() for n, c in self.files.items()}, **changes}
        (self.root / "assets/provenance.json").write_text(json.dumps(record))

    def test_reviewed_images_are_accepted(self):
        self.write()
        self.assertEqual(2, len(screenshots.load_assets("1.0.0", self.root)))

    def test_unreviewed_changed_or_wrong_images_are_refused(self):
        with self.assertRaises(ValueError):
            screenshots.load_assets("1.0.0", self.root)
        self.write()
        (self.root / "assets/iphone/02.png").write_bytes(png(1320, 2868))
        with self.assertRaisesRegex(ValueError, "Not the reviewed"):
            screenshots.load_assets("1.0.0", self.root)
        (self.root / "assets/iphone/02.png").unlink()
        for changes in ({"version": "0.9.0"}, {"reviewedBy": ""}, {"sourceSha": "abc"}):
            self.write(**changes)
            with self.assertRaises(ValueError):
                screenshots.load_assets("1.0.0", self.root)
        for bad in (png(1000, 2000), png(1320, 2868, color_type=6)):
            self.files["iphone/01.png"] = bad
            self.write()
            with self.assertRaises(ValueError):
                screenshots.load_assets("1.0.0", self.root)


class ReleaseTests(unittest.TestCase):
    ENVIRONMENT = {"APP_BUNDLE_ID": "com.phillipfisher.goodpuzzles", "APP_GROUP_ID": "group.com.phillipfisher.goodgames"}

    def test_the_source_has_the_registered_identity(self):
        with patch.dict(os.environ, self.ENVIRONMENT):
            self.assertEqual(CONFIG["version"], release.source_identity())
        with patch.dict(os.environ, {**self.ENVIRONMENT, "APP_BUNDLE_ID": "com.example"}), self.assertRaises(ValueError):
            release.source_identity()

    def test_build_numbers_only_go_up(self):
        self.assertEqual("3.1", release.next_build([], 3, 1))
        self.assertEqual("3.2", release.next_build(["2.1", "1"], 3, 2))
        self.assertEqual("41.1", release.next_build(["40.3", "7"], 3, 1))
        with self.assertRaises(ValueError):
            release.next_build(["9999"], 3, 1)

    def test_only_a_confirmed_upload_is_a_delivery(self):
        with tempfile.TemporaryDirectory() as folder, patch.dict(os.environ, {"SIGNING_DIR": folder}):
            self.assertEqual({}, release.receipt())
            for answer in ("", "{}", '{"product-errors": [{"message": "no"}]}'):
                (Path(folder) / "receipt.json").write_text(answer)
                with self.assertRaises(ValueError):
                    release.delivery()


class ContentTests(unittest.TestCase):
    def test_changed_or_missing_content_stops_a_release(self):
        staged = {"puzzles/a.goodpuzzle": b"a", "frames/b.png": b"b"}
        with patch.object(release, "staged_content", return_value=staged), redirect_stdout(io.StringIO()):
            release.check_content(staged.__getitem__)
            for packaged in ({**staged, "frames/b.png": b"optimized"}, {"puzzles/a.goodpuzzle": b"a"}):
                with self.assertRaisesRegex(ValueError, "frames/b.png"):
                    release.check_content(packaged.__getitem__)


class WorkflowTests(unittest.TestCase):
    def test_callers_pin_one_reviewed_commit_and_only_start_by_hand(self):
        pins = set()
        for name in ("ios-testflight", "ios-screenshots", "app-store-metadata"):
            text = (ROOT / f".github/workflows/{name}.yml").read_text(encoding="utf-8")
            pins.add(text.split(f"phillipfisher/Good.Games/.github/workflows/{name}.yml@")[1].split()[0])
            self.assertIn("workflow_dispatch:", text)
            for trigger in ("push:", "schedule:", "pull_request", "secrets: inherit"):
                self.assertNotIn(trigger, text)
        self.assertEqual(1, len(pins))
        self.assertRegex(pins.pop(), r"^[0-9a-f]{40}$")
        self.assertNotIn("secrets.", (ROOT / ".github/workflows/ios-screenshots.yml").read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()

#!/usr/bin/env python3
"""Compares appstore/listing.json with App Store Connect and applies only allowlisted fields.

Adapted from GoodPixel. Never touches builds, prices, declarations, review or release.
"""
import argparse
import base64
import contextlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import time
from urllib.error import HTTPError, URLError
from urllib.parse import quote, urlencode, urlsplit
from urllib.request import Request, HTTPRedirectHandler, build_opener
import xml.etree.ElementTree as ET

ORIGIN = "https://api.appstoreconnect.apple.com"
BUNDLE_ID = "com.phillipfisher.goodpuzzles"
EDITABLE = {"PREPARE_FOR_SUBMISSION", "DEVELOPER_REJECTED", "METADATA_REJECTED", "REJECTED", "INVALID_BINARY"}
VERSION_FIELDS = {"description": 4000, "promotionalText": 170, "keywords": 100,
                  "supportUrl": 2048, "marketingUrl": 2048, "whatsNew": 4000}
APP_FIELDS = {"privacyPolicyUrl": 2048, "name": 30, "subtitle": 30}
ROOT = Path(__file__).resolve().parents[3]
META_PATH = ROOT / "appstore/listing.json"


def validate(data):
    required = {"appId", "bundleId", "platform", "version", "locale", "copyright", "versionMetadata", "appMetadata"}
    if not isinstance(data, dict) or set(data) != required:
        raise ValueError("Unexpected or missing listing keys")
    if (data["bundleId"], data["platform"]) != (BUNDLE_ID, "IOS"):
        raise ValueError("Wrong app or platform")
    # null means that no preview has confirmed the ID yet. Then nothing can be applied.
    if data["appId"] is not None and not (isinstance(data["appId"], str) and re.fullmatch(r"[0-9]{6,12}", data["appId"])):
        raise ValueError("Invalid Apple app ID")
    if not isinstance(data["version"], str) or not re.fullmatch(r"\d+(?:\.\d+){1,2}", data["version"]):
        raise ValueError("Expected an exact marketing version such as 1.0")
    if data["locale"] != "en-US":
        raise ValueError("Only the existing English (US) localization is managed")
    if not isinstance(data["copyright"], str) or not 1 <= len(data["copyright"]) <= 200:
        raise ValueError("Invalid copyright")
    for key, allowed in (("versionMetadata", VERSION_FIELDS), ("appMetadata", APP_FIELDS)):
        attrs = data[key]
        if not isinstance(attrs, dict) or not attrs or set(attrs) - set(allowed):
            raise ValueError(f"Unexpected or missing fields in {key}")
        for name, value in attrs.items():
            if not isinstance(value, str) or not value.strip() or len(value) > allowed[name]:
                raise ValueError(f"Invalid length or type: {name} (max {allowed[name]})")
            if name.endswith("Url"):
                u = urlsplit(value)
                if u.scheme != "https" or not u.hostname or u.username or u.password or any(c.isspace() for c in value):
                    raise ValueError(f"Expected public HTTPS URL: {name}")
    if not {"description", "promotionalText", "keywords", "supportUrl", "marketingUrl"} <= set(data["versionMetadata"]):
        raise ValueError("Missing version listing field")
    if "privacyPolicyUrl" not in data["appMetadata"]:
        raise ValueError("Missing privacy policy URL")
    keywords = data["versionMetadata"]["keywords"]
    if any(not word or word != word.strip() for word in keywords.split(",")):
        raise ValueError("Keywords must be comma-separated without surrounding spaces")
    if len(keywords.encode("utf-8")) > 100:
        raise ValueError("Keywords exceed conservative 100-byte limit")
    return data


def b64(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def der_to_raw(der):
    # ECDSA P-256: DER SEQUENCE of two INTEGERs; JWT ES256 uses fixed-width r||s.
    if len(der) < 8 or der[0] != 0x30 or der[1] != len(der) - 2:
        raise ValueError("Unexpected P-256 DER signature")
    pos = 2
    parts = []
    for _ in range(2):
        if pos + 2 > len(der) or der[pos] != 2:
            raise ValueError("Malformed ECDSA integer")
        size = der[pos + 1]
        chunk = der[pos + 2:pos + 2 + size]
        if not 1 <= size <= 33 or len(chunk) != size or chunk[0] & 0x80:
            raise ValueError("Malformed ECDSA integer")
        parts.append(int.from_bytes(chunk, "big").to_bytes(32, "big"))
        pos += 2 + size
    if pos != len(der):
        raise ValueError("Trailing ECDSA data")
    return b"".join(parts)


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class Apple:
    def __init__(self, issuer, key_id, key_path):
        self.issuer, self.key_id, self.key_path = issuer, key_id, key_path
        self.opener = build_opener(NoRedirect())

    def token(self):
        now = int(time.time())
        header = {"alg": "ES256", "kid": self.key_id, "typ": "JWT"}
        claims = {"iss": self.issuer, "iat": now, "exp": now + 600, "aud": "appstoreconnect-v1"}
        signing_input = ".".join(b64(json.dumps(x, separators=(",", ":")).encode()) for x in (header, claims))
        p = subprocess.run(["openssl", "dgst", "-sha256", "-sign", str(self.key_path)],
                           input=signing_input.encode(), capture_output=True, check=False)
        if p.returncode:
            raise ValueError("Could not sign JWT with configured Apple key")
        return signing_input + "." + b64(der_to_raw(p.stdout))

    def request(self, method, path, payload=None):
        url = path if path.startswith(ORIGIN + "/") else ORIGIN + path
        u = urlsplit(url)
        if u.scheme != "https" or u.netloc != "api.appstoreconnect.apple.com" or not u.path.startswith("/v1/"):
            raise ValueError("Unexpected Apple API URL")
        req = Request(url, method=method, data=json.dumps(payload).encode() if payload else None,
                      headers={"Authorization": "Bearer " + self.token(),
                               "Accept": "application/json", "Content-Type": "application/json"})
        try:
            with self.opener.open(req, timeout=45) as response:
                if response.status == 204:
                    return {}
                return json.load(response)
        except HTTPError as e:
            # Do not print headers, tokens, raw responses, or credentials.
            try:
                errors = json.load(e).get("errors", [])
                codes = ", ".join(str(x.get("code", ""))[:100] for x in errors)
            except (ValueError, AttributeError):
                codes = ""
            raise RuntimeError(f"Apple {method} {u.path}: HTTP {e.code} {codes}") from None
        except URLError:
            raise RuntimeError(f"Apple {method} {u.path}: network request failed") from None

    def list(self, path, **params):
        path += "?" + urlencode({"limit": 100, **params})
        result = []
        seen = set()
        while path:
            if path in seen or len(seen) >= 30:
                raise ValueError("Unexpected API pagination")
            seen.add(path)
            body = self.request("GET", path)
            result.extend(body["data"])
            path = body.get("links", {}).get("next")
        return result


def exactly_one(items, label):
    if len(items) != 1:
        raise ValueError(f"Expected one {label}; found {len(items)}. No changes made.")
    return items[0]


def resource_path(item):
    return "/v1/" + item["type"] + "/" + quote(item["id"], safe="")


def state(item):
    a = item["attributes"]
    return a.get("appVersionState") or a.get("state") or a.get("appStoreState")


def find_app(api, config):
    """The one registered app with our bundle ID, which must also be the one in listing.json."""
    apps = [a for a in api.list("/v1/apps", **{"filter[bundleId]": BUNDLE_ID}) if a["attributes"]["bundleId"] == BUNDLE_ID]
    app = exactly_one(apps, f"app registered as {BUNDLE_ID}")
    if config["appId"] is not None and app["id"] != config["appId"]:
        raise ValueError("Apple app identity mismatch")
    return app


def version_key(value):
    """1.0 and 1.0.0 are the same version. App Store Connect names the first one 1.0."""
    parts = tuple(map(int, value.split(".")))
    return parts + (0,) * (3 - len(parts))


def same_version(api, app, config):
    return [v for v in api.list(f"/v1/apps/{app['id']}/appStoreVersions", **{"filter[platform]": "IOS"})
            if v["attributes"]["platform"] == "IOS" and version_key(v["attributes"]["versionString"]) == version_key(config["version"])]


def ensure_version(api, config, app, apply):
    root = "/v1/apps/" + app["id"]
    versions = api.list(root + "/appStoreVersions", **{"filter[platform]": "IOS"})
    versions = [v for v in versions if v["attributes"]["platform"] == "IOS"]
    target = config["version"]
    for v in versions:
        print(f"Apple has version {v['attributes']['versionString']}: {state(v)}")
    if any(version_key(v["attributes"]["versionString"]) == version_key(target) for v in versions):
        return True
    if any(version_key(v["attributes"]["versionString"]) > version_key(target) for v in versions):
        raise ValueError("Requested missing version is not newer than existing versions")
    if any(state(v) in EDITABLE or state(v) in {"WAITING_FOR_REVIEW", "IN_REVIEW", "PENDING_DEVELOPER_RELEASE", "PENDING_APPLE_RELEASE", "PROCESSING_FOR_APP_STORE", "WAITING_FOR_EXPORT_COMPLIANCE"} for v in versions):
        raise ValueError("Another iOS version is already in progress; no version created")
    if not apply:
        print(f"Preview: would create editable iOS version {target}; no changes made.")
        return False
    api.request("POST", "/v1/appStoreVersions", {"data": {
        "type": "appStoreVersions",
        "attributes": {"platform": "IOS", "versionString": target, "releaseType": "MANUAL"},
        "relationships": {"app": {"data": {"type": "apps", "id": app["id"]}}}
    }})
    print(f"Created iOS version {target} with manual release.")
    return True


def plan(api, config, app):
    root = "/v1/apps/" + app["id"]
    version = exactly_one(same_version(api, app, config), "matching iOS version")
    if state(version) not in EDITABLE:
        raise ValueError(f"Version is not editable ({state(version)}). No changes made.")
    locale = config["locale"]
    loc = exactly_one([x for x in api.list(resource_path(version) + "/appStoreVersionLocalizations")
                       if x["attributes"]["locale"] == locale], "version localization")
    info = exactly_one([x for x in api.list(root + "/appInfos") if state(x) in EDITABLE], "editable app info")
    info_loc = exactly_one([x for x in api.list(resource_path(info) + "/appInfoLocalizations")
                            if x["attributes"]["locale"] == locale], "app info localization")
    result = []
    for item, desired, allowed_type in ((loc, config["versionMetadata"], "appStoreVersionLocalizations"),
                                          (version, {"copyright": config["copyright"], "versionString": config["version"]}, "appStoreVersions"),
                                          (info_loc, config["appMetadata"], "appInfoLocalizations")):
        if item["type"] != allowed_type:
            raise ValueError("Unexpected resource type")
        changed = {k: v for k, v in desired.items() if item["attributes"].get(k) != v}
        if changed:
            result.append((item, changed))
    return result


def sync(api, config, apply=False):
    app = find_app(api, config)
    print(f"Verified app {app['id']} ({BUNDLE_ID}).")
    if config["appId"] is None:
        print(f'Put "appId": "{app["id"]}" into appstore/listing.json before applying.')
        if apply:
            raise ValueError("The app ID is not recorded yet. No changes made.")
    print("Not managed here, check in App Store Connect: build, price, availability, categories, age rating, "
          "content rights, App Privacy, export compliance and review notes.")
    if not ensure_version(api, config, app, apply):
        return
    changes = plan(api, config, app)
    if not changes:
        print("Listing already matches desired metadata.")
        return
    for item, attrs in changes:
        for name, value in sorted(attrs.items()):
            print(f"{item['type']}.{name}:\n  Apple: {json.dumps(item['attributes'].get(name), ensure_ascii=False)}\n  Here:  {json.dumps(value, ensure_ascii=False)}")
    if not apply:
        print("Preview only: no requests to modify Apple were made.")
        return
    # Plan all target resources before the first write. Apple does not support a
    # transaction spanning these resources; a failed subsequent run is safe to retry.
    for item, attrs in changes:
        path = resource_path(item)
        api.request("PATCH", path, {"data": {"type": item["type"], "id": item["id"], "attributes": attrs}})
        actual = api.request("GET", path)["data"]["attributes"]
        if any(actual.get(k) != v for k, v in attrs.items()):
            raise RuntimeError(f"Read-back did not match {item['type']}; inspect Apple and rerun.")
        print(f"Verified {item['type']} update.")
    print("Metadata synchronized. No build, review submission or release was performed.")


def project_version():
    project = ET.parse(ROOT / "src/Good.Puzzles.App/Good.Puzzles.App.csproj").getroot()
    return project.findtext("./PropertyGroup/ApplicationDisplayVersion")


@contextlib.contextmanager
def connect():
    names = ("APP_STORE_CONNECT_ISSUER_ID", "APP_STORE_CONNECT_KEY_ID", "APP_STORE_CONNECT_PRIVATE_KEY")
    values = [os.environ.get(n, "") for n in names]
    if not all(values):
        raise ValueError("Missing required App Store Connect Actions secrets")
    issuer, key_id, private = values
    if not re.fullmatch(r"[A-Za-z0-9]+", key_id) or not re.fullmatch(r"[0-9a-fA-F-]{36}", issuer):
        raise ValueError("Invalid Apple API credential identifiers")
    with tempfile.TemporaryDirectory() as directory:
        key = Path(directory) / "AuthKey.p8"
        key.touch(mode=0o600)
        key.write_text(private.replace("\r", "").strip() + "\n", encoding="utf-8")
        yield Apple(issuer, key_id, key)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=["validate", "preview", "apply"])
    parser.add_argument("--file", type=Path, default=META_PATH)
    args = parser.parse_args()
    config = validate(json.loads(args.file.read_text(encoding="utf-8")))
    project = project_version()
    if config["version"] != project:
        raise ValueError(f"The listing is for {config['version']}, the app project is {project}")
    requested = os.environ.get("APP_STORE_VERSION")
    if requested and requested != config["version"]:
        raise ValueError("The requested version is not the one in appstore/listing.json")
    if args.mode == "validate":
        print("Listing metadata valid.")
        return
    with connect() as api:
        sync(api, config, apply=args.mode == "apply")


if __name__ == "__main__":
    try:
        main()
    except (ValueError, RuntimeError, OSError, KeyError) as e:
        raise SystemExit(f"Listing sync failed: {e}") from None


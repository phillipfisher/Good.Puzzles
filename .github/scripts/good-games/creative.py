#!/usr/bin/env python3
"""Upload approved images and place on the editable Good Puzzles version; never delete library assets or submit."""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import struct
import tempfile
import time
from urllib.parse import urlsplit
from urllib.request import Request, build_opener

import listing
import screenshots
ROOT = Path(__file__).resolve().parents[3] / "appstore"
SCREEN = "APP_SCREENSHOT"
HEADER = "PRODUCT_PAGE_HEADER_ASSET"
SEARCH_RESULTS = "APP_STORE_SEARCH_RESULTS_ASSET"
SCREEN_CAT = "APP_SCREENSHOTS_AND_PREVIEWS"
CREATIVE_CAT = "CREATIVE_ASSETS"
READY = {"PREPARE_FOR_SUBMISSION", "READY_FOR_REVIEW", "WAITING_FOR_REVIEW", "IN_REVIEW", "ACCEPTED", "APPROVED"}


def load_assets():
    assets = []
    for directory, sizes, category in (("iphone", {(1260,2736),(1290,2796),(1320,2868)}, SCREEN_CAT), ("ipad", {(2048,2732),(2064,2752)}, SCREEN_CAT)):
        for path in sorted((ROOT / "assets" / directory).glob("*.png")):
            content = path.read_bytes()
            if content[:16] != b"\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR" or struct.unpack(">II", content[16:24]) not in sizes or content[24:26] != b"\x08\x02":
                raise ValueError(f"Invalid RGB PNG or dimensions: {path.name}")
            dims = struct.unpack(">II", content[16:24])
            name = "GoodPuzzles-" + hashlib.sha256(content).hexdigest()[:24] + "-" + path.stem[:42]
            assets.append({"path": path, "content": content, "dims": dims, "category": category, "device": directory, "name": name})
    if not 1 <= sum(a["device"] == "iphone" for a in assets) <= 10 or not 1 <= sum(a["device"] == "ipad" for a in assets) <= 10:
        raise ValueError("Expected 1-10 reviewed screenshots each for iPhone and 13-inch iPad")
    return assets


def load_creative_assets():
    """Only use the explicitly reviewed pair; keep screenshot manifest checks separate."""
    manifest = ROOT / "creative-selection.json"
    if not manifest.exists():
        return []
    selected = json.loads(manifest.read_text(encoding="utf-8"))
    config = json.loads((ROOT / "listing.json").read_text(encoding="utf-8"))
    if selected["version"] != config["version"] or selected["locale"] != config["locale"]:
        raise ValueError("Creative selection does not match the listing version/locale")
    expected = {"promo": (5244, 2950), "search": (1920, 1280)}
    result = []
    for row in selected["assets"]:
        device = row["device"]
        path = ROOT / row["path"]
        if device not in expected or path.parent != ROOT / "assets" / device or path.suffix != ".png":
            raise ValueError("Unexpected creative asset path")
        content = path.read_bytes()
        dims = struct.unpack(">II", content[16:24])
        if (content[:16] != b"\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR" or content[24:26] != b"\x08\x02"
            or dims != expected[device] or list(dims) != row["dimensions"] or hashlib.sha256(content).hexdigest() != row["sha256"]):
            raise ValueError(f"Creative asset integrity or dimensions failed: {path.name}")
        name = "GoodPuzzles-" + hashlib.sha256(content).hexdigest()[:24] + "-" + path.stem[:42]
        result.append({"path":path,"content":content,"dims":dims,"category":CREATIVE_CAT,"device":device,"name":name})
    if sorted(a["device"] for a in result) != sorted(expected):
        raise ValueError("Expected exactly one reviewed header and one reviewed search asset")
    return result


def relationship(kind, identifier):
    return {"data": {"type": kind, "id": identifier}}


def payload(kind, attrs, relationships=None, identifier=None):
    data = {"type": kind, "attributes": attrs}
    if relationships:
        data["relationships"] = relationships
    if identifier:
        data["id"] = identifier
    return {"data": data}


def preflight(api, config):
    return screenshots.preflight(api, config)


def targets(ref, asset):
    dims = asset["dims"]
    placement_type = SCREEN if asset["category"] == SCREEN_CAT else SEARCH_RESULTS if asset["device"] == "search" else HEADER
    specs = {s["specId"] for s in ref["imageSpecs"]
             if s["dimensions"]["minWidth"] <= dims[0] <= s["dimensions"]["maxWidth"]
             and s["dimensions"]["minHeight"] <= dims[1] <= s["dimensions"]["maxHeight"]
             and any(x.lower().lstrip(".") == "png" for x in s["fileExtensions"]) and len(asset["content"]) <= s["maxFileSize"]}
    if not specs:
        raise ValueError(f"No Apple specification for {dims}")
    feature = listing.exactly_one([f for f in ref["features"] if f["featureId"] == "APP_STORE_VERSIONS"], "store version feature")
    policies = {p["placementType"]: {g: l["maxCount"] for l in p["groupLimits"] for g in l["groupIds"]} for p in feature["placementPolicies"]}
    profiles = {p["placementProfileGroupId"]: p for p in ref["placementProfileGroups"]}
    result = []
    for typ in ref["placementTypes"]:
        tid = typ["placementTypeId"]
        if tid != placement_type: continue
        if asset["category"] not in typ["acceptsAssetCategories"]: continue
        candidates = []
        for mapping in typ["specMappings"]:
            group = mapping["placementGroupId"]
            compatible = specs.intersection(mapping["specs"])
            if not compatible or group not in policies.get(tid, {}): continue
            if asset["category"] == SCREEN_CAT and asset["device"].upper() not in group: continue
            if asset["category"] == CREATIVE_CAT:
                platform = profiles.get(group, {}).get("platform", "")
                if any(x in platform for x in ("MAC","TV","VISION","WATCH")): continue
            candidates.append((tid, group, compatible, policies[tid][group]))
        if asset["category"] == SCREEN_CAT and len(candidates) > 1:
            preferred = [c for c in candidates if (("IPHONE_DYNAMIC_ISLAND_LARGE" in c[1] or "IPHONE" in c[1] and "69" in c[1]) if asset["device"] == "iphone" else ("IPAD" in c[1] and ("LARGE" in c[1] or "13" in c[1])))]
            if len(preferred) == 1: candidates = preferred
            else: raise ValueError(f"Ambiguous {asset['device']} placement: {[c[1] for c in candidates]}")
        result.extend(candidates)
    if not result:
        raise ValueError(f"No compatible Apple placement for {asset['path'].name}; specs={sorted(specs)}; available placement types={[(t['placementTypeId'], t['acceptsAssetCategories'], t['specMappings']) for t in ref['placementTypes'] if t['placementTypeId'] == placement_type]}; policy groups={policies.get(placement_type)}")
    return result


def upload_parts(content, operations):
    if not operations: raise ValueError("Missing upload operations")
    ranges = sorted((o["offset"], o["length"]) for o in operations)
    end = 0
    for offset, length in ranges:
        if offset != end or length <= 0: raise ValueError("Invalid upload ranges")
        end += length
    if end != len(content): raise ValueError("Upload ranges do not cover exact bytes")
    opener = build_opener(listing.NoRedirect())
    for op in operations:
        u = urlsplit(op["url"])
        if u.scheme != "https" or not u.hostname or not u.hostname.endswith(".apple.com") or u.username or u.password or op["method"] != "PUT":
            raise ValueError("Unexpected Apple upload endpoint")
        headers = {h["name"]: h["value"] for h in op["requestHeaders"]}
        if any(k.lower() in ("authorization","cookie") for k in headers): raise ValueError("Unexpected upload auth header")
        try:
            with opener.open(Request(op["url"], data=content[op["offset"]:op["offset"]+op["length"]], headers=headers, method="PUT"),timeout=60) as resp:
                if not 200 <= resp.status < 300: raise RuntimeError("Upload did not succeed")
        except Exception:
            raise RuntimeError("Apple asset byte upload failed; retry after inspecting reservation") from None


def get_image(api, library, asset, existing):
    matches = [x for x in existing if x["attributes"].get("referenceName") == asset["name"]]
    if len(matches) > 1: raise ValueError("Duplicate matching Apple assets")
    if matches:
        image = api.request("GET", listing.resource_path(matches[0]))["data"]
        a = image["attributes"]
        if a["fileSize"] != len(asset["content"]) or a["category"] != asset["category"]: raise ValueError("Existing asset differs")
    else:
        image = api.request("POST","/v1/appAssetLibraryImages",payload("appAssetLibraryImages",
                    {"fileName":asset["path"].name,"fileSize":len(asset["content"]),"category":asset["category"],"referenceName":asset["name"]},
                    {"assetLibrary":relationship("appAssetLibraries",library["id"])}))["data"]
    if image["attributes"]["state"] == "AWAITING_UPLOAD":
        upload_parts(asset["content"], image["attributes"]["uploadOperations"])
        api.request("PATCH",listing.resource_path(image),payload("appAssetLibraryImages",{"uploaded":True},identifier=image["id"]))
    return image


def wait_ready(api, image, asset, allowed):
    until = time.monotonic() + 240
    while time.monotonic() < until:
        image = api.request("GET",listing.resource_path(image))["data"]
        a = image["attributes"]
        if a["state"] in READY:
            if a.get("specId") not in allowed: raise ValueError("Apple processed image into an unexpected specification")
            print("Processed:", asset["path"].name, flush=True)
            return image
        if a["state"] not in {"UPLOAD_COMPLETE","AWAITING_UPLOAD"}: raise ValueError(f"Asset processing state {a['state']}: {asset['path'].name}")
        time.sleep(5)
    raise RuntimeError("Apple processing pending; rerun to resume without duplicating")


def placements(api, loc, typ, group):
    return api.list(listing.resource_path(loc)+"/placements", **{"filter[placementType]":typ,"filter[placementGroup]":group,"sort":"placementGroupPosition","include":"image"})


def image_id(p):
    return p.get("relationships",{}).get("image",{}).get("data",{}).get("id")


def create_placement(api, loc, typ, group, identifier):
    return api.request("POST","/v1/appAssetLibraryPlacements",payload("appAssetLibraryPlacements",
        {"placementType":typ,"placementGroup":group},{"image":relationship("appAssetLibraryImages",identifier),"appStoreVersionLocalization":relationship("appStoreVersionLocalizations",loc["id"])}))["data"]


def replace_creative_placement(api, loc, typ, group, previous, new_image):
    """Replace only the explicitly authorized single-slot placement, retaining the old library asset."""
    old_image = image_id(previous)
    current = placements(api, loc, typ, group)
    if len(current) != 1 or current[0]["id"] != previous["id"] or image_id(current[0]) != old_image:
        raise ValueError("Creative placement changed unexpectedly")
    try:
        api.request("DELETE", "/v1/appAssetLibraryPlacements/" + listing.quote(previous["id"], safe=""))
        create_placement(api, loc, typ, group, new_image)
    except (ValueError, RuntimeError, OSError, KeyError):
        actual = placements(api, loc, typ, group)
        if len(actual) == 1 and image_id(actual[0]) == new_image:
            return actual
        if not actual:
            create_placement(api, loc, typ, group, old_image)
            restored = placements(api, loc, typ, group)
            if len(restored) != 1 or image_id(restored[0]) != old_image:
                raise RuntimeError("Creative replacement failed; restoration could not be verified") from None
            raise RuntimeError("Creative replacement failed; previous placement restored") from None
        raise
    actual = placements(api, loc, typ, group)
    if len(actual) != 1 or image_id(actual[0]) != new_image:
        raise RuntimeError("Creative replacement verification failed")
    return actual


def sync(api, config, assets, apply, replace_creatives=False):
    loc, library, ref = preflight(api,config)
    groups = {}
    by_asset = {}
    for asset in assets:
        ts = targets(ref,asset)
        by_asset[asset["name"]] = ts
        for typ,group,_,limit in ts:
            g=groups.setdefault((typ,group),{"limit":limit,"assets":[]})
            g["assets"].append(asset)
            if len(g["assets"]) > limit: raise ValueError("Apple placement limit exceeded")
    existing = api.list(listing.resource_path(library)+"/images")
    by_id = {x["id"]:x["attributes"].get("referenceName") for x in existing}
    # Unmanaged images are never replaced by a routine metadata run.
    # Only an explicit creative-only apply can replace a single creative slot.
    creative_ids = {x["id"] for x in existing if x["attributes"].get("category") == CREATIVE_CAT}
    for (typ,group),g in groups.items():
        g["current"]=placements(api,loc,typ,group)
    for (typ,group),g in groups.items():
        desired={a["name"] for a in g["assets"]}
        if len(g["current"]) > g["limit"]: raise ValueError("Unexpected existing placement count")
        g["replace"] = None
        if any(by_id.get(image_id(p)) not in desired for p in g["current"]):
            if (replace_creatives and typ in {HEADER, SEARCH_RESULTS} and g["limit"] == 1
                and len(g["current"]) == 1 and image_id(g["current"][0]) in creative_ids):
                g["replace"] = g["current"][0]
                print(f"Authorized creative-only replacement: {typ}/{group}; preserving old library asset", flush=True)
            else:
                raise ValueError(f"Unmanaged media found in {typ}/{group}; will not overwrite")
        print(f"{typ}/{group}: {len(g['assets'])} desired, {len(g['current'])} existing",flush=True)
    if not apply:
        print("Read-only asset preview; no upload or placement")
        return
    images = {a["name"]:get_image(api,library,a,existing) for a in assets}
    for a in assets:
        allowed = set.intersection(*(set(t[2]) for t in by_asset[a["name"]]))
        images[a["name"]] = wait_ready(api,images[a["name"]],a,allowed)
    for (typ,group),g in groups.items():
        current = placements(api,loc,typ,group)
        if g["replace"]:
            current = replace_creative_placement(api,loc,typ,group,g["replace"],images[g["assets"][0]["name"]]["id"])
        elif (replace_creatives and typ == SEARCH_RESULTS and g["limit"] == 1 and not g["current"]
              and len(current) == 1 and image_id(current[0]) in {images[a["name"]]["id"] for a in assets if a["device"] == "promo"}):
            # Apple may reuse the just-uploaded universal header in search.
            current = replace_creative_placement(api,loc,typ,group,current[0],images[g["assets"][0]["name"]]["id"])
        p_by_img = {image_id(p):p["id"] for p in current}
        if len(p_by_img)!=len(current) or set(p_by_img)-{images[a["name"]]["id"] for a in g["assets"]}: raise ValueError("Placement state changed unexpectedly")
        order = []
        for a in g["assets"]:
            image=images[a["name"]]
            if image["id"] not in p_by_img:
                p=create_placement(api,loc,typ,group,image["id"])
                p_by_img[image["id"]]=p["id"]
            order.append(p_by_img[image["id"]])
        if len(order)>1 and [p["id"] for p in placements(api,loc,typ,group)] != order:
            api.request("POST","/v1/appAssetLibraryPlacementOrderingRequests",payload("appAssetLibraryPlacementOrderingRequests",
                {"placementGroup":group},{"orderedPlacements":{"data":[{"type":"appAssetLibraryPlacements","id":p} for p in order]},"appStoreVersionLocalization":relationship("appStoreVersionLocalizations",loc["id"])}))
        actual=placements(api,loc,typ,group)
        if [p["id"] for p in actual]!=order: raise RuntimeError("Placement verification failed")
        print(f"Verified {len(actual)} placements: {typ}/{group}",flush=True)
    print("All requested media placements verified. No review or release submitted.")


def main():
    p=argparse.ArgumentParser()
    p.add_argument("mode",choices=["validate","preview","apply"])
    p.add_argument("--creative-only",action="store_true",help="Sync only the reviewed header and search image")
    p.add_argument("--replace-creatives",action="store_true",help="Explicitly authorize replacement of single-slot header/search placements only")
    args=p.parse_args()
    if args.replace_creatives and not args.creative_only:
        p.error("--replace-creatives requires --creative-only")
    creatives=load_creative_assets()
    if args.creative_only and not creatives:
        raise ValueError("No reviewed creative pair")
    assets=creatives if args.creative_only else load_assets()+creatives
    config=listing.validate(json.loads((ROOT/"listing.json").read_text()))
    if args.mode=="validate":
        print(f"Validated {len(assets)} RGB PNG assets.");return
    with listing.connect() as api:
        listing.find_app(api, config)
        sync(api,config,assets,args.mode=="apply",args.replace_creatives)


if __name__=="__main__":
    try: main()
    except (ValueError,RuntimeError,OSError,KeyError) as e: raise SystemExit(f"Asset sync failed: {e}") from None


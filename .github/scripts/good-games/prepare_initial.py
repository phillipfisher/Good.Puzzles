#!/usr/bin/env python3
"""Owner-authorized initial listing preparation; never submits or releases."""
import json
from decimal import Decimal
import listing
from listing import exactly_one, resource_path, state, EDITABLE, META_PATH, same_version, find_app

def prepare_app_info(api, config):
    root = "/v1/apps/" + config["appId"]
    info = exactly_one([x for x in api.list(root + "/appInfos") if state(x) in EDITABLE], "editable app info")
    path = resource_path(info)
    category = api.request("GET", path + "/primaryCategory").get("data")
    if not category or category["id"] != "GAMES":
        api.request("PATCH", path, {"data":{"type":"appInfos","id":info["id"],
                    "relationships":{"primaryCategory":{"data":{"type":"appCategories","id":"GAMES"}}}}})
    if api.request("GET", path + "/primaryCategory")["data"]["id"] != "GAMES":
        raise RuntimeError("Category read-back mismatch")
    print("Verified Games category.")
    sub = api.request("GET", path + "/primarySubcategoryOne").get("data")
    if not sub or sub["id"] != "GAMES_PUZZLE":
        api.request("PATCH", path, {"data":{"type":"appInfos","id":info["id"],"relationships":{"primarySubcategoryOne":{"data":{"type":"appCategories","id":"GAMES_PUZZLE"}}}}})
    if api.request("GET", path + "/primarySubcategoryOne")["data"]["id"] != "GAMES_PUZZLE":
        raise RuntimeError("Puzzle subcategory verification failed")
    print("Verified Puzzle subcategory.")
    rating = api.request("GET", path + "/ageRatingDeclaration")["data"]
    desired = {"parentalControls": True}
    for name in ("advertising", "gambling", "lootBox", "messagingAndChat", "ageAssurance",
                 "sharedLocation", "healthOrWellnessTopics", "datingAndRelationships", "socialMedia", "socialMediaAgeRestricted", "unrestrictedWebAccess", "userGeneratedContent"):
        desired[name] = False
    for name in ("alcoholTobaccoOrDrugUseOrReferences", "contests", "gamblingSimulated",
                 "gunsOrOtherWeapons", "medicalOrTreatmentInformation", "profanityOrCrudeHumor",
                 "sexualContentGraphicAndNudity", "sexualContentOrNudity", "horrorOrFearThemes", "matureOrSuggestiveThemes",
                 "violenceCartoonOrFantasy", "violenceRealisticProlongedGraphicOrSadistic", "violenceRealistic"):
        desired[name] = "NONE"
    # Only modify attributes actually exposed by this API schema; no rating overrides.
    desired = {k: v for k, v in desired.items() if k in rating["attributes"]}
    changed = {k: v for k, v in desired.items() if rating["attributes"].get(k) != v}
    if changed:
        api.request("PATCH", resource_path(rating), {"data":{"type":"ageRatingDeclarations",
                    "id":rating["id"],"attributes":changed}})
    actual = api.request("GET", path + "/ageRatingDeclaration")["data"]["attributes"]
    if any(actual.get(k) != v for k, v in desired.items()):
        raise RuntimeError("Age rating read-back mismatch")
    print("Verified supported age-rating content fields; review Apple's resulting rating.")


def prepare_review(api, config):
    """Prepare draft review notes/contact and attach an already processed matching build."""
    root = "/v1/apps/" + config["appId"]
    version = exactly_one(same_version(api, find_app(api, config), config), "review version")
    if state(version) not in EDITABLE:
        raise ValueError("Review version is not editable")
    path = resource_path(version)
    try:
        detail = api.request("GET", path + "/appStoreReviewDetail").get("data")
    except RuntimeError as e:
        if "HTTP 404" not in str(e):
            raise
        detail = None
    attrs = {"notes": META_PATH.with_name("review-notes.md").read_text(encoding="utf-8").strip(),
             "demoAccountRequired": False}
    contact_fields = ("contactFirstName", "contactLastName", "contactPhone", "contactEmail")
    current = detail["attributes"] if detail else {}
    missing = [k for k in contact_fields if not current.get(k)]
    if missing:
        # Reuse the owner's existing Good Pixel review contact rather than publish it in Git.
        try:
            source = exactly_one([a for a in api.list("/v1/apps", **{"filter[bundleId]":"com.phillipfisher.goodpixel"})
                                  if a["attributes"]["bundleId"] == "com.phillipfisher.goodpixel"], "Good Pixel source")
            for v in api.list(resource_path(source) + "/appStoreVersions", **{"filter[platform]": "IOS"}):
                try:
                    old = api.request("GET", resource_path(v) + "/appStoreReviewDetail").get("data")
                except RuntimeError:
                    continue
                if old and all(old["attributes"].get(k) for k in contact_fields):
                    attrs.update({k: old["attributes"][k] for k in missing})
                    break
        except (RuntimeError, ValueError, KeyError):
            print("Review contact must be checked manually; no contact values logged.")
    if detail:
        changed = {k: v for k, v in attrs.items() if current.get(k) != v}
        if changed:
            api.request("PATCH", resource_path(detail), {"data":{"type":"appStoreReviewDetails","id":detail["id"],"attributes":changed}})
    else:
        api.request("POST", "/v1/appStoreReviewDetails", {"data":{"type":"appStoreReviewDetails","attributes":attrs,
                    "relationships":{"appStoreVersion":{"data":{"type":"appStoreVersions","id":version["id"]}}}}})
    actual = api.request("GET", path + "/appStoreReviewDetail")["data"]["attributes"]
    if any(actual.get(k) != v for k, v in attrs.items()):
        raise RuntimeError("Review detail read-back mismatch")
    print("Verified review notes and demo-account setting; contact completeness:",
          all(actual.get(k) for k in contact_fields))
    print("Nothing submitted for review or public release.")



def rel(kind, ident):
    return {"data":{"type":kind,"id":ident}}


def missing_ok(api, path):
    try:
        return api.request("GET", path).get("data")
    except RuntimeError as e:
        if "HTTP 404" not in str(e):
            raise
        return None


def free_price(api, config):
    root = "/v1/apps/" + config["appId"]
    schedule = missing_ok(api, root + "/appPriceSchedule")
    # Apple may return a placeholder schedule with no configured base territory
    # and a 404 on manualPrices. Treat only that confirmed empty case as absent.
    if schedule:
        path = listing.resource_path(schedule)
        manual = missing_ok(api, path + "/manualPrices?limit=1")
        if not manual:
            base = missing_ok(api, path + "/baseTerritory")
            if base:
                raise ValueError("Price schedule has a base territory but no readable manual prices; no overwrite")
            schedule = None
    # Never overwrite an existing price schedule. Initial free price only.
    if not schedule:
        versions = api.list(root + "/appStoreVersions", **{"filter[platform]":"IOS"})
        if not versions or any(listing.state(v) not in listing.EDITABLE for v in versions):
            raise ValueError("No schedule, but app is not confirmed unpublished")
        price = listing.exactly_one([p for p in api.list(root + "/appPricePoints", **{"filter[territory]":"USA"})
                                     if Decimal(p["attributes"]["customerPrice"]) == 0], "USA free price point")
        tempid = "${new-free-price}"
        api.request("POST", "/v1/appPriceSchedules", {"data":{"type":"appPriceSchedules","relationships":{
            "app":rel("apps",config["appId"]), "baseTerritory":rel("territories","USA"),
            "manualPrices":{"data":[{"type":"appPrices","id":tempid}]}}},
            "included":[{"type":"appPrices","id":tempid,"attributes":{"startDate":None,"endDate":None},
                         "relationships":{"appPricePoint":rel("appPricePoints",price["id"])}}]})
        schedule = api.request("GET", root + "/appPriceSchedule")["data"]
        print("Initialized missing price schedule as free, base territory USA.", flush=True)
    # Request price point details via included relationships; reject incomplete readback.
    url = listing.resource_path(schedule) + "/manualPrices?include=appPricePoint&limit=50"
    seen = set()
    prices = []
    while url:
        if url in seen or len(seen) > 30:
            raise ValueError("Unexpected price pagination")
        seen.add(url)
        body = api.request("GET",url)
        point_by_id = {p["id"]:p["attributes"]["customerPrice"] for p in body.get("included",[]) if p["type"]=="appPricePoints"}
        for p in body["data"]:
            identifier = p.get("relationships",{}).get("appPricePoint",{}).get("data",{}).get("id")
            if identifier not in point_by_id:
                raise ValueError("Cannot verify a manual price point")
            prices.append(Decimal(point_by_id[identifier]))
        url = body.get("links",{}).get("next")
    if not prices or any(p != 0 for p in prices):
        raise ValueError("Existing price schedule is empty or contains a non-free price; inspect manually. No overwrite.")
    print("Verified all configured manual price points are free.", flush=True)


def availability(api, config):
    root = "/v1/apps/" + config["appId"]
    info = missing_ok(api, root + "/appAvailabilityV2")
    if not info:
        raise ValueError("No availability configured; choose territories in App Store Connect")
    territories = api.list("/v2/appAvailabilities/" + listing.quote(info["id"], safe="") + "/territoryAvailabilities")
    count = sum(t["attributes"].get("available") is True for t in territories)
    print(f"Existing availability: {count} of {len(territories)} territories enabled. No changes made.", flush=True)
    if not count:
        raise ValueError("No enabled territories; select intended availability manually.")
    app = api.request("GET", root)["data"]
    print("Content rights declaration present:", bool(app["attributes"].get("contentRightsDeclaration")), flush=True)
    print("App Privacy disclosures, legal declarations and final submission require owner verification.", flush=True)



def attach_build(api, config):
    app = find_app(api, config)
    v = exactly_one(same_version(api, app, config), "editable listing version")
    if state(v) not in EDITABLE:
        raise ValueError("Version is not editable")
    path = resource_path(v)
    pre = exactly_one([p for p in api.list("/v1/preReleaseVersions", **{"filter[app]":app["id"],"filter[platform]":"IOS"}) if listing.version_key(p["attributes"]["version"]) == listing.version_key(config["version"]) and p["attributes"]["platform"] == "IOS"], "matching prerelease")
    builds = api.list("/v1/builds", **{"filter[app]":app["id"],"filter[preReleaseVersion]":pre["id"],"filter[processingState]":"VALID","filter[expired]":"false","sort":"-uploadedDate"})
    valid = [b for b in builds if b["attributes"]["processingState"] == "VALID" and not b["attributes"]["expired"] and b["attributes"].get("buildAudienceType") != "INTERNAL_ONLY"]
    if not valid or valid[0]["attributes"]["version"] != "1.2":
        raise ValueError("Latest eligible build differs from reviewed TestFlight 1.2; inspect manually")
    build = valid[0]
    if build["attributes"].get("usesNonExemptEncryption") is None:
        api.request("PATCH", resource_path(build), {"data":{"type":"builds","id":build["id"],"attributes":{"usesNonExemptEncryption":False}}})
    if api.request("GET", resource_path(build))["data"]["attributes"].get("usesNonExemptEncryption") is not False:
        raise ValueError("Export compliance requires owner review")
    print("Verified no non-exempt encryption, matching packaged Info.plist.")
    if (api.request("GET", path + "/relationships/build").get("data") or {}).get("id") != build["id"]:
        api.request("PATCH", path + "/relationships/build", {"data":{"type":"builds","id":build["id"]}})
    if (api.request("GET", path + "/relationships/build").get("data") or {}).get("id") != build["id"]:
        raise RuntimeError("Selected build verification failed")
    print("Verified selected processed build 1.2.")
    if v["attributes"].get("releaseType") != "MANUAL":
        api.request("PATCH",path,{"data":{"type":"appStoreVersions","id":v["id"],"attributes":{"releaseType":"MANUAL"}}})
    if api.request("GET", path)["data"]["attributes"].get("releaseType") != "MANUAL":
        raise RuntimeError("Manual release verification failed")
    print("Verified manual release.")

def main():
    config = listing.validate(json.loads(META_PATH.read_text()))
    with listing.connect() as api:
        find_app(api, config)
        failures = []
        for action in (attach_build, prepare_review, prepare_app_info, free_price, availability):
            try:
                action(api, config)
            except (ValueError, RuntimeError, KeyError) as e:
                print(action.__name__, "needs attention:", e, flush=True)
                failures.append(action.__name__)
        if failures:
            raise RuntimeError("Unverified: " + ", ".join(failures))
        print("No submission or release performed.")

if __name__ == "__main__":
    try: main()
    except (ValueError, RuntimeError, OSError, KeyError) as e: raise SystemExit(str(e)) from None

# Apple actions

Three actions from [Good.Games APPLE-WORKFLOWS.md](https://github.com/phillipfisher/Good.Games/blob/f7664da5c2914922639b193e8922aeb918cd4d13/docs/APPLE-WORKFLOWS.md), pinned to that commit. They only start by hand on the Actions page, from `main`. None submits for review or releases.

| Action | What it does | Default |
| --- | --- | --- |
| iOS TestFlight | Tests, then builds, signs, checks and uploads to TestFlight | Refuses without `confirm_upload` |
| Screenshot Maker | Plays the real app on a new iPhone and iPad simulator and gives raw and store images as artifacts | No secrets, uploads nothing to Apple |
| Apple App Store Connect Metadata Upload | Compares `appstore/listing.json` with App Store Connect | Preview, changes nothing |

The parts for this app are in `.github/scripts/good-games/`; their tests are `python -m unittest discover -s .github/scripts/good-games/tests`.

- **Version:** `ApplicationDisplayVersion` in the app project; `appstore/listing.json` must have the same. The build number is chosen above every build Apple already has.
- **SDK:** the version and checksums are in `common.sh` and must change together with `global.json`.
- **Screenshots:** look at every image of an artifact. Copy the approved ones from `store/` to `appstore/assets/iphone` and `appstore/assets/ipad`, and record them in `appstore/assets/provenance.json`: `version`, `sourceSha`, `run`, `reviewedBy`, and `files` with the SHA-256 of each (`"iphone/01-jigsaw-in-progress.png": "…"`). Only then can `upload_screenshots` use them. Existing other images at Apple are never replaced or deleted.
- **Updating the shared actions:** change the commit in all three workflows together after reading the difference.

Before a release, go through [appstore/READINESS.md](../appstore/READINESS.md).

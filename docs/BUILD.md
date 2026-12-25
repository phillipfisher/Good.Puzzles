# Build and test

Needs the .NET SDK from `global.json` and the MAUI workloads (`dotnet workload install maui`). The starter puzzles, Good.Frame and Good.Family are part of the repository, so a clone builds without anything next to it.

1. Check the local packages: `cd packages && sha256sum -c SHA256SUMS`.
2. Test: `dotnet test --project tests/Good.Puzzles.Tests`, and `python -m unittest discover -s .github/scripts/good-games/tests` for the release scripts.
3. Build:
   - Windows: `dotnet build src/Good.Puzzles.App -f net11.0-windows10.0.19041.0`
   - Android: `dotnet build src/Good.Puzzles.App -f net11.0-android -c Release`. For a debug APK installed by hand add `-p:EmbedAssembliesIntoApk=true`.
   - iOS (needs a Mac): `dotnet build src/Good.Puzzles.App -f net11.0-ios -p:RuntimeIdentifier=iossimulator-arm64`

iOS uses the bundle ID `com.phillipfisher.goodpuzzles`. The application ID `com.example.goodpuzzles.dev` of the other systems and the debug signing are for development only. TestFlight, screenshots and the store listing: [APPLE-RELEASE.md](APPLE-RELEASE.md). A Windows debug build uses the family database in the folder `GOODFAMILY_TEST_STORE` instead of the real Good Family data. Its game saves still go to the normal local folder.

## Projects

| Project | Holds |
| --- | --- |
| Good.Puzzles.Core | Rules: random numbers, sliding boards, jigsaw outlines and groups, attempts, results, rewards |
| Good.Puzzles.Content | Reading and checking puzzle packages, the picture list, downloads and their storage limit |
| Good.Puzzles.Play | Saving, the player session for Good.Frame, drawing and gestures with SkiaSharp, without MAUI |
| Good.Puzzles.App | Pages, controls, sounds and platform parts |

## Bundled content

`eng/content.lock.json` pins the commit of Good.Puzzles.Content and the hash of every package. `python eng/check_content.py <checkout>` proves that the puzzles in the app are exactly those; CI and the release do the same. To take new content: change the lock on purpose, run `eng/sync_content.py` into an empty folder, review it and replace `Resources/Raw/puzzles`.

The avatar frames and sounds are drawn and computed by `eng/art/make_art.py`; see [eng/art/README.md](../eng/art/README.md).

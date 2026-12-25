# Claude implementation plan and acceptance gates
Implement full v1, not a PoC. Each phase compiles/tests independently when environment permits; commit direct main, report real evidence. Do not substitute mock screenshots or generated APIs. Use test fixtures, never actual player data. Continue independent phases if platform tooling is blocked.

1. **Baseline**: read all specs, resolve package and content pins, run content repo validator/tests, install starter bundles, scaffold solution/projects/CI and compile core. Verify exact icon sources. Implement shared Good.Frame shell on compatible real packages; verify pinned preview.4 package and real FamilyDeleteGuard registration. Add frozen versioned save examples and contract fixtures. No release.
2. **Sliding vertical slice**: deterministic PRNG/shuffle, permutation validation, input and renderer, both modes, presets, picture Box Top, completion, per-profile atomic persist; property/random tests and visual checks. Gate all preset sizes and offline startup.
3. **Jigsaw vertical slice**: canonical shared paths, rendering/hit-test, rigid transforms, drag/rotate, group union/anchor, free assembly, shake/edge preview/fit, save/restore. Geometry golden tests, real gestures, worst-case 256-piece tests. No simplistic rectangular pieces substituted; actual tabs/sockets and image clipping.
4. **Library and accessibility**: real gallery/setup/continue, cache/update/offline/validation, screen reader accessible alternatives, dark/light, large text, portrait/landscape, pointer/keyboard. Implement local frame rewards after completion (original art, source and approval status). Test multiple independent profiles, blocked/expired lifecycle, delete protection with actual supported package. Every failure/cancel leaves previous valid state.
5. **Polish and performance**: compare actual small-phone & tablet layout against UX, test touch conflicts/drop/cancel, memory under repeated image changes, 256-piece FPS, animation reduced motion, background audio mixing, resume orientation. Verify save queue disk full/atomic recovery and no profile races. Keep optimization measured. Accessibility and family physical-signing evidence explicit.
6. **Release preparation**: adopt three standard workflows and app-specific tested adapters (docs/RELEASE.md), real screenshot fixtures and store draft. Do not upload or submit. Verify build/package version/identity, URLs, licenses, privacy disclosures and required App Store fields with owner when authorized. Run all tests; list missing real device evidence and release gates.

## Acceptance matrix
| Area | Required evidence |
|---|---|
| Rule engine | Property tests seeded across all sizes, shuffle parity, invalid moves, group geometry, transitive snap, shake invariant, exact completion idempotency |
| Visual | Pixel check solved photo has no gaps/seams, actual Skia paths tabs/sockets, screenshot each gameplay orientation and Box Top roundtrip, accessible UI labels, no clipping |
| Persistence | Atomic save on normal action/back/background/limit, disk full, corrupt/unknown versions, interrupted commit, replay retains completion, guard before every reset/delete |
| Content | Hash validation, safe archive paths/limits, manifest matching catalog, local bundles verified, offline/withdrawal/cache/no-progress-loss, thumbnail visually inspected |
| Family | Actual shared shell and packages; profile-specific state, no direct DB, PIN/blocked/limit enforcement, no bypass, real guarded deletion, physical signed interop on supported targets |
| Performance | Report device/OS/build, actual FPS/memory with 256 pieces (goal 60 FPS; low-end >=30), no native-resource leak, touch latency |
| Release | CI and platform outputs, screenshot iPhone & 13-inch iPad, metadata preview no mutation; remaining signing/credentials/ASC/manual review explicitly noted |

Final report: source commit, package/content SHAs, test commands/counts/results, device/platform screenshots and limitations, no uploads or claims not evidenced. Document any spec deviation and why; preserve confirmed features.

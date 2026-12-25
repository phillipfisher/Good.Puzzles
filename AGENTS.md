# Agent instructions — Good Puzzles
Read CLAUDE.md and all docs linked from README.md before implementing. The owner-confirmed scope is sliding picture/number puzzles and traditional jigsaws, reflected in upstream catalog revision 3. Never implement magic squares in v1.

- C#/.NET MAUI + SkiaSharp; use actual compatible Good.Frame/Good.Family packages and shared shell, not fake APIs or direct family DB access. Preserve exact IDs. Game owns saves and content only.
- No ads, IAP, monetization, telemetry, accounts, tracking, forced network, clocks/lives/energy, or cloud service. No profile management here.
- No unrelated repository writes. Good.Games, Good.Frame and Good.Family are read-only for the implementation assignment; report conflicts. Do not change Apple signing, publish packages, submit or release.
- Direct main commits, no PRs on this assignment. Review existing HEAD first and never overwrite unrelated work. Preserve license. Tests and evidence for each phase; do not pretend a build, device run or release succeeded.
- Product-specific art and layout are delegated design proposals; starter puzzle art may be used for implementation/testing, shipping remains subject to normal content review. Approved Good Games icon is already approved, no repeat approval.
- Never use real profile data, PINs, photos, secrets or production backup files in tests/logs.

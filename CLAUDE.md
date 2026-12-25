# Claude Code — implement Good Puzzles
You are implementing the full first real release, not a prototype, from the spec and playable content fixtures in these repositories. Work through every phase in docs/IMPLEMENTATION.md, test each phase before advancing, and finish both modes. Use the simplest architecture that satisfies the acceptance criteria. Do not ask the owner to repeat settled design choices.

1. Read AGENTS.md, README.md and all linked specifications; inspect current HEAD to preserve new work.
2. Read the pinned upstream sources in eng/references.json and their actual APIs; inspect latest main at start, record reviewed exact commits, version and any differences before changing a pin.
3. Resolve real compatible shared packages, including delete protection. Use the compatible preview.4 pinned source/package chain and real FamilyDeleteGuard described in docs/INTEGRATION.md; do not fake or downgrade needed parental controls. Verify actual restore/build and integration tests.
4. Clone Good.Puzzles.Content at the locked revision and verify all fixtures, then copy the exact starter packages and catalog into app resources as documented.
5. Execute phases 1–6, committing tested increments directly to main (no PR). Don't implement additional puzzle types or speculative abstractions. If a signing/device/package dependency is unavailable, keep working on unaffected core and UI/tests; record the precise limitation and next action.
6. Deliver evidence (commit, tests, app build targets, actual capture checks, known gaps). Never submit for review, change provisioning or upload a TestFlight build without the owner's explicit request.

Principal UX: correct neighboring jigsaw pieces snap permanently together and move as one. Shake It Up redistributes only loose unsnapped, unplaced pieces; Box Top toggles to the complete image and back without losing state or camera. The content is offline and freely replayable.

The owner corrected magic squares to sliding puzzles on December 24, 2026. The shared catalogs and website were corrected on December 25, 2026; stable game IDs and other portfolio/family standards remain authoritative.

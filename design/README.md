# Screen wireframes (documentation, not game UI)
Original low-fidelity layouts follow UX.md; exact typography and responsive dimensions are implemented and tested in MAUI. The wireframes are not store screenshots and do not reproduce existing apps.

Phone portrait, home:
```
 Good Puzzles               [Player ▾]
 ┌────────────────────────────────────┐
 │ Continue: Sunflower Farm    4×4   │
 └────────────────────────────────────┘
 ┌───────────────┐  ┌────────────────┐
 │ Picture tiles │  │ Interlocking   │
 │ Sliding       │  │ Jigsaw         │
 │ Puzzles       │  │ Puzzles        │
 └───────────────┘  └────────────────┘
 [Settings]                       [About]
```
Gallery: back/header, filter chips, adaptive square art grid showing name, downloaded state, completion; tap tile opens setup. Setup: image above six responsive preset buttons, options and primary play/continue.
```
 <  Sunflower Farm
 ┌────────────────────────────────────┐
 │                                    │
 │      square picture preview        │
 │                                    │
 └────────────────────────────────────┘
 Difficulty
 [4]   [12]    [30]
 [80] [144]   [256]
 [ ] Allow piece rotation
 [x] Board assist
 [             Play                  ]
```
Sliding play: camera fit square board, 3×3 sample with empty cell, accessible tiles; optional number overlay, reference toggle. Jigsaw play: workspace around target rectangle with scattered loose pieces and joined cluster (illustrative).
```
 <  Sunflower Farm
 ┌────────────────────────────────────┐
 │  loose       ┌ ─ ─ ─ ─ ─ ─┐     │
 │     piece    │    board    │     │
 │              │             │  ◇  │
 │              └ ─ ─ ─ ─ ─ ─┘     │
 │  joined group ▧▧   loose  loose   │
 │               ▧                  │
 └────────────────────────────────────┘
 [Box Top] [Shake It Up] [Edges Only]
 [Fit View] [Settings]  (wrap if needed)
```
Box Top: matched header/toggle; replace whole mat with full image, independent preview zoom, same button closes.
```
 <  Sunflower Farm
 ┌────────────────────────────────────┐
 │                                    │
 │        uncut complete image         │
 │                                    │
 └────────────────────────────────────┘
 [Box Top ✓]                       [Fit]
```
Completion: full image, "Puzzle complete!", primary Replay, Change Difficulty and Library. Tablet landscape optionally retains toolbar vertically; never hide Box Top or Shake It Up behind an undiscoverable gesture. Real Good.Frame screens are not reproduced here. Additional error/recovery and settings states are in UX.md.

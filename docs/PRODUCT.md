# Product contract — v1
Status: owner-confirmed modes and signature mechanics, design defaults delegated to ChatGPT 2026-12-24. Implementation to be done by Claude Code. Stable runtime game ID: good-puzzles. iOS title: Good Puzzles (registered according to portfolio, actual App Store identity must be checked). Goals: cozy, simple, accessible, playable without networking or pressure, satisfying for children and adults. No advertising, purchases, time limits, move limits, daily streaks, premium packs or rankings.

## Modes
- Sliding pictures (primary): square tiles from image, one blank lower-right in solved layout, return missing picture tile at completion. Classic numbered mode works without artwork. The same image can also be a jigsaw.
- Traditional jigsaw: curved interlocking tabs/sockets. Assemble anywhere; permanently join correct neighbors into rigid groups; groups move and rotate as a unit. Board placement anchors pieces optionally, never required to complete a connected puzzle. Shake It Up, Edges Only, Box Top, Fit View.
- No magic squares, Sudoku, custom photo import, online features or other engines in v1. Future engines can share catalog, saves and shell without pretending to share their rules.

## Difficulty presets
| Level | Sliding grid | Jigsaw grid/pieces |
|---|---|---|
| Beginner | 2×2 | 2×2 / 4 |
| Easy | 3×3 | 3×4 / 12 |
| Medium | 4×4 | 5×6 / 30 |
| Hard | 5×5 | 8×10 / 80 |
| Expert | 6×6 | 12×12 / 144 |
| Master | 8×8 | 16×16 / 256 |

Rows × columns; non-square jigsaw grid of a square source means slightly rectangular cells, no distortion. User can choose any supported preset, image or number board with no unlocks. Optional quarter-turn rotation for jigsaw (off by default; generated shuffle places random rotations only when enabled). Board placement assist on by default for Beginner/Easy, off otherwise, changeable mid-session. Number overlays on sliding image tiles on for Beginner, off otherwise, toggle anytime. Default first experience: Easy, picture sliding or jigsaw based on selected mode. Move counter optional, off by default; no mandatory timer. Hint tools are unlimited and free. No scoring penalty. No difficulty gate by age.

## Loop
Select eligible profile → main menu → choose mode → select image (unless numbered) → select preset/options → start or continue → solve → celebrate → back/replay/change difficulty. Continue lists at most one active attempt per puzzle/mode/preset/rotation variant (see data). Result retains completion for each distinct configuration; replay is free, new shuffle, preserves recorded best completion. Reset current unfinished attempt is explicit and protected by family guard. No undo in v1: moving a piece back is ordinary play; connections never separate. No progress-loss on hint use.

## Achievements / frames
A light non-expiring optional set: first completed sliding board, first completed jigsaw, complete both modes with same image, 10 distinct image IDs completed. Use game-owned cosmetic frame art and state; no obligation to equip, no duplicate unlocks. Earned frame remains even if an individual puzzle result is reset (unless an explicit guarded reset of all game achievements). No notification permission. Art must pass standard provenance and visual review before shipping. Frame selection through real Good.Frame screens.

## Content
Original images, curated for all ages. Square opaque source with recognizable detail at both 2×2 and 16×16; image selection category and thumbnail. All bundled pictures available offline, downloadable catalog can grow; numbers always available. No separate image copies per difficulty. Withdrawals stop new downloads or remove catalog entry, not local existing saves/cache automatically. No automatic seasonal deadlines. No artwork or game content taken from another game. User's profile identity is never sent to servers.

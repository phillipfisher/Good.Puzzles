# Screens and interaction design
Use approved shared UI palette, native text, Good.Frame actual profile and policy screens. Gameplay adopts warm neutral puzzle mat (light oatmeal / dark charcoal), optional high contrast mat; puzzle art stays untouched. Avoid ornate gradients or unnecessary text outside menus. 48dp min interactive target where possible, safe-area padding, visible labels (toolbars wrap/overflow at large text), high contrast focus indicator; no tiny unlabeled icons. English initially; all strings in resources. Support portrait and landscape, tablet and resizable Windows; board/camera unaffected by resizing.

| Screen | Content / behavior |
|---|---|
| Shared launch/picker/PIN/access | Actual Good.Frame shell; loading, blocked, PIN, time warning/expiry, unavailable/retry. Never bypass. |
| Home | Good Puzzles, active player badge, Continue (most recent attempt), two large cards: Sliding Puzzles, Jigsaw Puzzles; settings, About. |
| Sliding mode | Picture Puzzles (default), Number Puzzles tabs; numbered opens presets without catalog. |
| Image gallery | Category chips All/Animals/Nature/etc from catalog; downloaded/available status, thumb, name, completion badge and accessible title; stable sort by category/title; continue state, empty/error/offline states; cached and bundled usable. |
| Puzzle setup | Large image (or numbered sample), six preset buttons with board/piece counts, conditional rotation/assist or overlays, Play/Continue. Explicit Start Over option only via guard. |
| Active sliding | Back, title, optional move count, square board, Box Top (picture), settings and fit when zoomed. Adjacent tap or directional swipe; no decorative toolbar clutter. |
| Active jigsaw | Back, compact title and optional count of pieces connected/anchored (avoid misleading percentage), large mat, bottom row Box Top / Shake It Up / Edges Only / Fit View / Settings. Control labels, filter indicator and toggle. |
| Box Top | Full uncut picture; same exact toggle at same location. Back closes preview first; no gameplay input. Preview zoom/pan/fit independent; return preserves workspace. |
| Quick settings | Mode-specific overlays/assist, audio, haptics; rotation locked for attempt; accessibility quick actions. Modal blocks board. |
| Completion | Unobstructed complete image or goal numbers, one celebration respecting reduced motion, Replay, Change Difficulty, Library. Frame reward only once and after persisted completion. No countdown. |
| Global settings | Gameplay defaults, Sound & Haptics, Appearance & Accessibility, Storage / Content, About. No profile admin. |
| Storage | Cache size vs limit, downloaded pictures, cellular toggle off, check now, clear only unused downloads; no progress loss. Destructive progress actions separate and guarded; no pressure to download. |
| About | Version, licenses, privacy, support, Good Games slogan, Good Family CTA where appropriate. |

Phone portrait: header 56dp + safe top, canvas takes flexible remaining space, toolbar 64dp + safe bottom. Use single row when labels fit, two rows or accessible labeled overflow when necessary. Landscape tablet: optional 200–300dp side tool rail, maximize board; gallery adaptive grid. Tall/large text: content screens scroll, play canvas minimum viable space with overflow tools and no overlay obscuring board. No fixed pixel dimensions. Orientation saves camera world center/scale, re-clamp only when necessary. Dynamic type, screen reader, keyboard/pointer test separately.

## Gesture state machine
Idle → PointerDown → tap or DragPiece/Pan → pointer up commits, cancel restores prior logical state. Second touch switches to Pinch after cancelling uncommitted drag; don't accidentally drop or snap. During animations input has one owner; interruption cancels visual animation while retaining committed state. On OS background, expiry, profile switch, or storage error stop input, cancel transient gesture and save. Tap-select / tap-place alternative in jigsaw; accessible list with piece number, edge/interior, connected count and selection; arrows or accessible Move controls translate selected group by small steps, rotate button if enabled, Place triggers same snap algorithm. Sliding screen reader labels each tile and available moves; keyboard focus remains logical. Feedback and affordances not color-only. Use native accessible controls or semantic overlay, not inaccessible Skia-only canvas.

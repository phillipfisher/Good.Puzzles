# Status — 2026-12-25

Version 1.0.0 is implemented: sliding pictures, sliding numbers and jigsaws, each in six sizes, with six bundled pictures. It is not submitted to or released in any store.

## Pins

| What | Pin |
| --- | --- |
| Good.Puzzles.Content | `af138cf04958857b5fb415c81437322d0b9ea7e0`, catalog SHA-256 `fd23f4d5…53f6`, packages in [eng/content.lock.json](../eng/content.lock.json) |
| Good.Games | `f7664da5c2914922639b193e8922aeb918cd4d13` (1.8.1), also the commit of the shared Apple actions |
| Good.Frame, Good.Family | 0.1.0-preview.4 from `b15d4d1e…` and `d45deec8…`, see [packages/README.md](../packages/README.md) |

## Evidence

| Area | Checked |
| --- | --- |
| Automated tests | 180 xUnit tests and 18 release script tests on Windows, and in CI on Windows and Linux. They cover every size of both modes, solvability, group geometry, snapping, Shake It Up, completion exactly once, drawing compared with the original picture, gestures, saves with damaged, newer and interrupted files and a full disk, package and download checks, and the real Good.Family client with a real database. |
| Delete protection | The Windows app with a protected test player and the real prompt: cancel and a wrong PIN change nothing, the right PIN leads to the game's own question, every action asks again, reset clears the progress. |
| Android | Emulator, API with predictive back, debug and trimmed release build: whole jigsaw solved by dragging, pieces joined with the buttons only, numbers solved, Box Top and back to the identical state, force stop and continue, rewards, dark, landscape, 200 % text, phone and 13-inch tablet size. |
| Windows | Debug build driven through accessibility: both modes, Box Top, Shake It Up, Edges Only, joining without dragging, solving, reward, storage and a real check for new pictures. |
| Performance | 256 pieces. Drawing one frame while dragging or panning takes 0.8 ms at phone and 4 ms at 13-inch iPad resolution (this PC, processor only); a complete redraw, needed when a movement starts or ends, 37 and 88 ms. On the emulator, showing any full-size canvas already takes most of the frame, so its 32 ms median says little about devices. Memory there: 167 MB. |
| iOS | Simulators only, see the runs below. |

## iOS runs

| Run | Commit | Result |
| --- | --- | --- |
| [TestFlight](https://github.com/phillipfisher/Good.Puzzles/actions/runs/51764685607) | `bc10ebc` | 1.0.0 (1.2) signed, uploaded and processed by Apple as valid. Not submitted, not released. |
| [Screenshot Maker](https://github.com/phillipfisher/Good.Puzzles/actions/runs/51759900714), iPhone | `d6f7d64` | All eight screens, among them joined pieces, Box Top and back to the same state, and a finished puzzle. |
| [Screenshot Maker](https://github.com/phillipfisher/Good.Puzzles/actions/runs/51754776302), iPad 13-inch | `c68d1cc` | Seven of eight screens. Box Top failed: its button was hidden from iOS accessibility. Fixed in `d6f7d64`. |

Open: a complete iPad set with the fixed button. Later runs on 2026-12-25 failed before the app started, because the simulator did not install it in time, the Mac lost its connection, or no Mac was free.

## Deviations from the specification

- A fifth project, `Good.Puzzles.Play`, holds saving, the player session, drawing and gestures without MAUI, so that they can be tested on every system.
- Package checksums are verified whenever a package is opened and by CI and the release, not for all packages at every start.
- Moving the view shows a prepared picture of the table that is drawn again at the end of the movement. This is the measured optimization the jigsaw specification allows.

## Open

- Physical iPhone, iPad and Android devices, with VoiceOver and TalkBack, frame rate and touch.
- Sharing players with the signed Good Family app on iOS (App Group) and Android (same signing key).
- Android and Windows still use the development ID and debug signing. Their store registration is undecided.
- Owner approval of the avatar frames, sounds, store texts and screenshots. See [appstore/READINESS.md](../appstore/READINESS.md).
- The shared reward page of Good.Frame shows light status bar icons on a light background on Android. It belongs to Good.Frame and was not changed.

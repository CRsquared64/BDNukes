# Trailer vs release: what is real and what is filmed

Checked in game with `tests/InGame/run-stage.sh PARITY` (a player-style run: real railgun, no capture mode, no scripted cameras, no yield override). Log lines are `PARITY <check> PASS|FAIL`.

## Verified identical to the release (all PASS)
| Shown / heard in the trailer | In-game check |
|---|---|
| O.D.I.N. railgun fires a 1 Tt shot at the Mun | The part's own yield list reaches 1e9 kt; selecting its last entry fires "1 Tt at Mun"; the beam lands about 2.9 s after launch (2 s charge, 0.6 s flight, no cinematic pacing) |
| The Mun is destroyed by that one shot | Ledger reports "499.85% of the 200.1 Gt it takes - shattered"; shatter time recorded; the real moon's renderers are off after the rupture |
| Breakup becomes a ring | 6600 orbiting rocks exist after the shatter; map screenshots at +1, +20 and +46 days show the banded ring |
| Bass thud on the railgun shot | The railgun's fire sound is `bdnukes_railgun_thud` (3.6 s stereo) and its audio source holds that clip |
| Rupture boom and crackle when the Mun breaks | Both clips load (5.8 s and 4.2 s stereo); each plays exactly once after a live shatter (counters = 1) |

## Not what a player gets by default (the trailer is edited footage)
- **Cameras**: all shots use scripted cameras (the long fly-along, the station view, the ring wide). The release's own camera is the Director mode or the normal flight camera.
- **Beam pacing**: the 6 s crossing needs the setting *Pace far shots* (off by default). Default: the beam lands in 0.6 s.
- **Ring time-lapse**: the ring forms over about six seconds of film. In the game it spreads over weeks of game time (46 days shown); the look matches, the speed does not.
- **Settings during filming**: radiation waves/overlays/belts, the detonation alert window, Director mode and persistent clouds were off. By default the alert window and radiation fronts appear (see the PARITY screenshots).
- **Fixed breakup seed** (210071): the exact plate layout is the same every shot in the film; in the game it varies per shatter.
- **Charge-up glow at the muzzle** is drawn by the test, not by the mod.
- **Sound**: the trailer track is a mix made for the film. In the game you hear only the railgun thud, the rupture boom and the crackle; the rising charge, the muffled station-view perspective and the ring drone exist only in the trailer.
- **Capture-only visual aids**: a soft dust glow on sub-pixel debris in the ring wide and live beam flicker timing are used only while filming.

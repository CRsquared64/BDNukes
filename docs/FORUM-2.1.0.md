# BDNukes 2.1.0 "O.D.I.N." (forum update post, draft)

Paste into the KSP forum thread. Replace the `SCREENSHOT:` lines with uploaded images (files in `docs/screenshots/2.1.0/`).

---

## BDNukes 2.1.0: O.D.I.N. ("Oh dear, it's nuclear!")

2.1.0 is about orbit and about worlds: a nuclear railgun station that can shoot asteroids out of the sky, and blasts big enough that a world remembers them, all the way up to a moon coming apart into a ring.

SCREENSHOT: docs/screenshots/2.1.0/cloud-from-above.jpg (a gigaton burst and its shock ring, seen from above)

### What's new

**O.D.I.N. orbital defence**
- New *O.D.I.N. Defence Controller* part. Put it on a craft with nuclear railguns and arm it: it watches for asteroids on a course for a world and shoots them, even when the station is far from you.
- Choose *Ask first*: the station stops time warp, asks you (Fire / Hold), and fires on its own authority in the last minutes before impact if you do not answer.
- A shot magazine (six shots, one more per game hour), so where you put the station matters.
- *Defence drills* in the part menu put a rock on a 20 minute collision course with the world you orbit. Stop it for funds and reputation (career); miss it and the world is hit.
- **O.D.I.N. Trainer**, a small tutorial station (stock parts plus BDNukes), is in the VAB's Stock tab.
- The strike planner shows which targets, on the ground or in space, a weapon can actually see, and why not when it can't.

SCREENSHOT: asteroid panel / authorisation prompt

**Worlds remember**
- Blasts add up on a world and are kept in the save: scarred ground, glowing magma cracks, a stripped atmosphere. It takes an enormous blast, or a great many in a short time (the damage halves every 20 Kerbin days), to push a world through its stages.
- A moon can be shattered: it swells with light, goes up, tears into thousands of rocks that then orbit the planet and, over weeks, spread into a **ring**.
- Mission Control reports each stage; a damaged world hazes its low sky with ash; in career a wrecked world can cost reputation (optional).
- World health is shown the same way in settings, the map, the tracking station and the alert.

SCREENSHOT: the Mun breakup / ring (still needed: the station firing at the Mun, then the ring from orbit)

**Gigaton and beyond**
- Railgun yields up to 1 Tt. Flash brightness follows the inverse square of distance: blinding up close, a faint point far off. Ground shock, pressure-wave echoes and ejecta rain for gigaton bursts.
- **Director mode** (setting): railgun shots are filmed automatically: the station, over the barrel, a fly-along behind the beam, the target as it dies.
- **New sounds**: a deep bass thud for the railgun, and a rupture boom with layered crackling when a moon shatters.
- **New cloud style** (setting, opt-in): a cheaper mushroom cloud with a dust pedestal, so big blasts cost much less frame time. Needs the shader bundle that ships in the download.
- Detonation alert themes (Classic, DEFCON, Geiger, Minimal) and five alert sounds.
- Settings presets (Cinematic, Performance, Realistic), collapsible sections and test scenarios you can fire from the window.

SCREENSHOT: docs/screenshots/2.1.0/mushroom-and-shock-ring.jpg (the new cloud style and the expanding shock ring)
SCREENSHOT: docs/screenshots/2.1.0/cloud-over-the-sea.jpg (an ocean burst)

### Fixed
The railgun beam wedge, the lava and crack ground jumping with the camera, freezes when a world takes damage (textures now paint on a worker thread), and blasts that whited the sky out with a hard-edged slab. Full list in the changelog.

### Known issues
Some 2.1.0 features have only been partly tested in game: the tsunami wave front can look hard-edged, the EMP backup and automatic defence run in the background only lightly tested, and the world-health map readout needs more checking. These are tracked in the issues repository and planned for 2.1.1.

### Install
Same as before: copy `GameData/BDNukes` (and `Ships` for the Trainer craft) into KSP, or use CKAN. Needs BDArmory Plus, ModuleManager and Harmony. The raymarched cloud shaders need DirectX 11 (Windows).

Download: https://github.com/CRsquared64/BDNukes/releases/tag/v2.1.0 (BDNukes-2.1.0.zip). Source and changelog: the repository.

TRAILER: link (the trailer uses scripted cameras, a ring time-lapse and a mixed soundtrack; see docs/TRAILER-PARITY.md for what is identical to the game)

# BDNukes

Cinematic, physically grounded nuclear weapons for [BDArmory Plus (BDA+)](https://github.com/BrettRyland/BDArmory) in Kerbal Space Program 1.12.

BDNukes adds 20 real-world nuclear weapon types (21 with Little Boy and Fat Man counted separately), from the 20-ton Davy Crockett to the 50-megaton Tsar Bomba. It replaces BDArmory's nuclear visuals and sound with a full effect whose size *and* character follow yield and burst environment, and it fixes several BDArmory nuclear bugs.
BDArmory's blast and thermal damage model is kept; BDNukes corrects its vacuum timing and EMP.

![Volumetric mushroom clouds](docs/screenshots/11-volumetric-fire.jpg)

| | |
|---|---|
| ![Salvo off an island](docs/screenshots/12-island-salvo.jpg) | ![Tsar Bomba from altitude](docs/screenshots/16-tsar-bomba.jpg) |
| ![Burst over the Space Center](docs/screenshots/17-ksc-burst.jpg) | ![Fireball over the launch stand](docs/screenshots/18-launch-stand-fireball.jpg) |
| ![Water burst and base surge](docs/screenshots/14-water-burst-surge.jpg) | ![Salvo seen from altitude](docs/screenshots/13-salvo-from-altitude.jpg) |
| ![Ocean mushroom](docs/screenshots/15-ocean-mushroom.jpg) | ![MIRV reentry](docs/screenshots/19-mirv-reentry.jpg) |
| ![A kerbal watching a salvo from orbit](docs/screenshots/20-kerbal-watching-from-orbit.jpg) | ![Orbital missile station over the salvo](docs/screenshots/21-orbital-missile-station.jpg) |
| ![Orbital missile platform](docs/screenshots/22-orbital-missile-platform.jpg) | |

<details><summary>1.0 sprite clouds (still used without the volumetric shaders)</summary>

![Ground burst over the Space Center](docs/screenshots/01-ground-burst-mushroom.jpg)

| | |
|---|---|
| ![Fireball and base surge](docs/screenshots/02-ground-burst-fireball-surge.jpg) | ![Megaton cap](docs/screenshots/03-megaton-cap.jpg) |
| ![Megaton pancake cap](docs/screenshots/04-megaton-pancake.jpg) | ![Burst on another world](docs/screenshots/05-other-worlds.jpg) |
| ![Desert burst](docs/screenshots/06-desert-burst.jpg) | ![Vacuum burst](docs/screenshots/08-vacuum-burst.jpg) |

</details>

## Weapons
All weapons are on their own **BDNukes** page in the VAB/SPH part list, sorted into Bombs, Missiles, ICBMs & Reentry Vehicles, Nuclear Artillery and Warheads. The page also collects BDArmory's own nuclear parts.

| Weapon | Type | Yield |
|---|---|---|
| W54 SADM | backpack demolition charge: place on EVA, set a timer, arm | 0.01–1 kt |
| M29 Davy Crockett (W54) | recoilless rifle, one-press manual fire | 20 t |
| AIM-47 Falcon (W42) | radar air-to-air missile | 0.25 kt |
| AIR-2 Genie (W25) | unguided air-to-air rocket, proximity and time fuze | 1.5 kt |
| B57 | depth bomb with a depth fuze, selectable yield | 5–20 kt |
| Mk 45 ASTOR (W34) | nuclear torpedo | 11 kt |
| Little Boy / Fat Man | WWII free-fall bombs, airburst fuze | 15 / 21 kt |
| MIM-14 Nike Hercules (W31) | surface-to-air missile | 20 kt |
| B61-12 | guided bomb, selectable yield | 0.3–50 kt |
| AGM-86B ALCM (W80) | cruise missile, selectable yield | 5 / 150 kt |
| MGM-31C Pershing II (W85) | road-mobile intermediate-range missile, selectable yield | 5–80 kt |
| UGM-133 Trident II D5 | submarine-launched ICBM, cold launch from under water | 8 × 100 kt |
| RSD-10 Pioneer (SS-20) | road-mobile intermediate-range missile with 3 MIRVs | 3 × 150 kt |
| Minuteman III + Mk21 RV (W87) | ICBM, plus a standalone reentry vehicle | 300 kt |
| R-36M2 Voevoda | ICBM with 10 MIRVs | 10 × 750 kt |
| B83 | parachute-retarded laydown bomb, selectable yield | 10 kt–1.2 Mt |
| Starfish Prime package (W49) | stack warhead for your own rocket, burst altitude up to 1,000 km | 1.4 Mt |
| LIM-49 Spartan (W71) | exo-atmospheric ABM | 5 Mt |
| R-36M2 Mod 6 | ICBM, single warhead | 20 Mt |
| AN602 Tsar Bomba | free-fall bomb with retarding chute | 50 Mt |

Fictional strike vehicles, flown from the strike planner (below):

| Vehicle | Type | Yield |
|---|---|---|
| OKV Orbital Interceptor | radar-cued space interceptor with RCS divert | 0.1 kt |
| OSV Orbital Strike Vehicle | a rod from the gods: separates, then flies a straight line at light-drive speed onto a point on the current body or its moons (needs a clear line to it) | 10 kt |
| Starlance | interplanetary: self-flown ascent, light-drive bus, 10 re-entry vehicles | 10 × 5 Mt |

The **Project Orion** nuclear pulse drive (10 m pusher plate, burning Nuclear Pulse Units) is in Engines.

Real dimensions, masses and burn times. Minimum launch ranges keep AI launchers outside their own blast. Ballistic missiles cut their motors once the trajectory reaches the target.

### Strike planner
Open it from its toolbar button in flight. It lists the strike weapons on the active vessel: BDArmory GPS ballistic missiles and the vehicles above.
1. Pick a body, then a target. You can use Kerbal Konstructs sites (if installed), the stock launch sites, a click in map view or on the ground, typed coordinates, or the point under a satellite.
2. Check that the weapon can reach the target, then launch.
3. Optionally follow the weapon in with the camera, then use the button to go back to the launcher.

Starlance needs a designator: another craft with a probe core or antenna already orbiting the target body.


### O.D.I.N. orbital defence (tutorial craft)
**O.D.I.N.** ("Oh dear, it's nuclear!") is an orbital station with a nuclear railgun and the **O.D.I.N. Defence Controller**. The craft **O.D.I.N. Trainer** (VAB, Stock tab) is the smallest working version: stock probe core, SAS module, battery, three RTGs and a dish, topped by the controller and one railgun. It uses only stock parts, BDArmory and BDNukes, and weighs about 15 t.
1. **Launch** it as one stack (a stock 2.5 m lifter that carries 15 t to a 100 km orbit will do) and circularise.
2. **Shoot a world:** open the strike planner, pick the body and target (points the railgun can see are green; grey ones say why they can't be hit), set the charge in the part menu and fire. Moons in direct line are fair game.
3. **Defend a world:** the controller's part menu shows **Armed**, **Only real threats**, **Range**, **Charge**, **Firing** (*At will* or *Ask first*) and **Fire if unanswered**. The magazine holds six shots and makes one more every game hour. With *Ask first* the station stops time warp, opens a prompt (Fire / Hold) and, if you do not answer, fires on its own in the last two minutes before impact. A station that is out of range keeps watch in the background.
4. **Practise:** the controller's part menu has **Defence drill** (small, medium, large). A rock is put on a collision course with the world you orbit, arriving in 20 minutes. Stop it and you get funds and reputation (career); miss and it hits the world and counts into the world-damage ledger.


## Bomb bays
Eight hollow fuselage sections that work like cargo bays: put a weapon inside, then open the belly doors to drop it. They are on the **Bomb Bays** page of the BDNukes tab and under Payload. Every bay carries at least two of the nuclear bombs.

| Bay | Shape | Length | Carries |
|---|---|---|---|
| Mk1 Bomb Bay, Short | 1.25 m round (the Mk1 fuselage's width) | 3.3 m | B57, Little Boy |
| Mk1 Bomb Bay | 1.25 m round | 6.6 m | B57, Little Boy, B61-12, B83 (two end to end) |
| Rectangular Bomb Bay, Short | the rectangular 2 m fuselage's cross-section (stacks with it) | 3.3 m | B57, Little Boy |
| Rectangular Bomb Bay | the rectangular fuselage's cross-section | 6.12 m | B57, Little Boy, B61-12, B83 (two end to end) |
| Mk2 Bomb Bay / Long | wide and low, the Mk2 fuselage's cross-section | 4.0 / 8.0 m | B57, Little Boy, B61-12, B83 |
| 2.5 m Bomb Bay | 2.5 m round | 4.0 m | all of those and Fat Man |
| 2.5 m Bomb Bay, Long | 2.5 m round | 8.5 m | all of those and the AN602 Tsar Bomba |

Each bay is skinned from its counterpart part's own texture. A bay has an outer node at each end (it stacks into the fuselage) and an inner node at each end like a stock cargo bay. Weapons are surface-attached to the inside of the roof with the doors open (the doors start open, like the stock bays', so a weapon can be placed). Closing the doors shields what is inside from the airflow (`ModuleCargoBay`). The doors have an *Open*/*Close* button and a *Toggle Bay Doors* action group. BDArmory opens a bay by itself for a weapon inside it (set *In Cargo Bay* on the weapon): select the weapon and fire as usual.

## Volumetric Explosions

With Volumetric Explosions installed, BDNukes draws every nuclear detonation and Volumetric Explosions draws all other explosions. BDNukes turns off Volumetric Explosions' own nuke handling (`Settings.ArmoryNukes`) at run time; its other switches are untouched. Set `volumetricExplosionsCompat = volumetric` in the BDNukes settings to let Volumetric Explosions draw the nukes instead, or `bdnukes` to force BDNukes. A Volumetric Explosions build that has no nuke switch falls back to the old behaviour.

## Aftermath

The first time you open a save after updating, choose **Enable Aftermath** or **Keep original effects**. Revisit the choices in the BDNukes flight toolbar. KSP saves these choices with each game. The original effects keep using your existing crater and wave preferences.

- Winter follows the total soot lofted by bursts that reach the ground over land, so it takes a big blast or many small ones. Soot grows more slowly than yield (as the burned area does): one 1, 10 or 100 kt burst leaves the sky alone, one megaton barely dims it, 5 Mt is a light winter, 50 Mt a heavy one, and twenty 100 kt or a hundred 10 kt bursts add up to a real overcast. Airbursts too high for the fireball to reach the ground add nothing. Storms build over several game minutes, with snow and windblown ground cover on cool, oxygenated ocean worlds. Dry worlds get dust. Local ash thins over six game hours.
- Ocean events raise moving wave trains that interact with floating vessels. The spray and waves age in game time, including across reloads. They do not permanently raise sea level.
- Major terrain scars survive the ordinary crater limit. They reshape local terrain and its colliders. Built-up sites retain their existing protection. **Fill in all craters** also clears preserved scars.
- Airless worlds get an expanding band of visual fragments. The fragments have no collision physics or individual vessel entries.
- **Asteroid destruction** starts off. If enabled, a nearby large event can permanently remove a lone stock asteroid. Active vessels, attached craft and crewed vessels are excluded. Disabling Aftermath hides climate effects and leaves terrain and destroyed objects as they are.

The storm deck, ash and sea spray use a shared 3D density field. A background task generates it once, then the renderer blends curved sections from back to front as the camera moves. Upper layers shade the ones underneath. When viewed from the side, spray and ash use vertical sections of the same field. The renderer blends orientations near diagonal views. Low quality uses 12 sections per orientation and the other presets use 24. This renderer works without the optional explosion shader bundle.

These effects use gameplay approximations. Winter changes local visuals without modifying the stock temperature model. Map view and distant scaled-space planet meshes retain their original appearance.

## Effects
- **Volumetric clouds (Windows / DirectX 11):** the fireball, cap, stem, skirt, surge and condensation are one raymarched volume of self-shadowing billows that flow, roll and drift with the wind. Ground bursts up to 150 kt play a baked Mantaflow simulation of the cloud forming. The fireball lights terrain and craft, the cloud casts its shadow, and the shock front bends the light behind it.
- **Craters:** surface and low bursts dig a persistent crater into the terrain (works with Parallax), leaving the space centre and other built-up sites alone. With EVE, blasts punch healing holes in the cloud decks.
- **Persistent clouds:** switch vessels, visit the space centre or reload, and a cloud carries on from the age it reached.
- **Yield-scaled:** fireball radius ~70 m·W^0.4 and cloud top ~5.8 km·W^0.26 (Glasstone & Dolan), with wider caps and longer timelines for megatons.
- **Cloud character, not just size:** styles (auto, desert, oceanic, tower, tropical megaton, Tsar, high altitude) shape the cap, stem, collars and colour. *Auto* reads the burst: ground or air, sea or land, biome, humidity, and whether the cap reaches the tropopause and flattens into a pancake.
- **Atmosphere:** flash, incandescent fireball, condensation rings and Wilson cloud, a visible shock front, a rolling toroidal cap of sun-lit cauliflower billows, a flowing dust stem, a fire-lit skirt and a base surge. Sound and camera shake arrive with the shock, muffled with distance.
- **Water bursts:** a water column, spray dome, white base surge and ring waves.
- **High altitude and vacuum:** a big red rising fireball and airglow, blending into the vacuum look. In vacuum: an X-ray flash, a filamentary debris shell, plasma along the magnetic field, and artificial auroras where field lines meet the air.
- **Aftermath:** a wind-drifted radioactive fallout plume, a scorched and bleached ground scar glowing at night, lingering fires and smoke, and lightning inside megaton clouds.
- **Radiation (optional):** kerbals in fallout or near ground zero take a dose that decays with time. Over 1 Sv brings sickness warnings and 6 Sv is fatal. Probe cores lose charge. Doses are saved with the game. There's a dosimeter and a Geiger crackle.
- **Multiple warheads:** MIRVs spread across a footprint. Many bursts at once automatically use fewer particles.
- **Early time:** rope-trick spikes under tower and low bursts, a Mach stem dust ring under air bursts, and EVE cloud decks lit by the fireball.
- **World effects:** forests flattened out to about 5 psi (with Parallax), a downwind fallout footprint that fades over game days, and firestorms after big bursts over land.
- **Space:** bursts above the atmosphere make artificial radiation belts that drain panels and probes and dose kerbals, high-altitude EMP over the horizon circle below, and a radiation front that crosses the whole system, drawn in map view, at a slower-than-light `waveSpeed` so you can watch it arrive.
- **Detonation alert:** any burst in the system sounds an alarm and opens a window with the yield, the range and the front's countdown to you and each planet. Burst sites, footprints, belts and fronts are drawn in map view and the tracking station.
- **Time warp:** clouds, fireballs and fallout age at the warped rate, including on-rails warp.

## Tools and hotkeys
| Key | What it does |
|---|---|
| Alt+F6 | Cinematic camera on/off (frames and orbits detonations near you; off by default, `cinematicCamera`) |
| Alt+F7 | Photo mode: slows or freezes the effects without pausing the game |
| Alt+F8 | Effects-range overlay: fireball, 20/5/1 psi and thermal rings around your nuke's predicted impact point |
| Alt+F10 | Replay the last detonation or salvo (visuals and sound only) |

The keys can be changed in `Settings.cfg` (`cinematicCameraKey`, `rangeOverlayKey`, `replayKey`).

## Fixes to BDArmory behaviour
- BDArmory Extended's **Small Nuclear Warhead** could never detonate. It now has a full fuze: arm/disarm, a detonate button and action group, impact, proximity, airburst and laydown fuzes.
- **Nuclear EMP did nothing** (a zero-length shielding raycast). It now works: hard EMP inside the thermal radius, recoverable EMP beyond it.
- **Vacuum bursts** timed damage at the sea-level blast speed and applied an air "suck-back" pull. They now use the debris-shell timing and no pull. Pooled explosions also no longer reuse stale air density.
- Bombs carrying a fuze no longer fall off their aircraft at spawn.

## Settings
Open the in-game window from the **BDNukes** toolbar button in flight. Pick a quality preset (Low / Medium / High / Ultra / Custom) or tune individual effects, then save. Saved values go to `GameData/BDNukes/PluginData/Settings.cfg`; the defaults and comments are in `GameData/BDNukes/Settings.cfg`.

## Requirements
- KSP 1.12.x
- BDArmory Plus (BDA+) 1.12 or later, with Physics Range Extender. The old BDArmory Continued 1.3.x line is not supported
- Harmony (`000_Harmony`)
- Module Manager
- BDArmory Extended (optional; needed for the Small Nuclear Warhead fix)
- EVE and Parallax are optional; BDNukes works with them. The volumetric cloud needs Windows (DirectX 11); elsewhere the sprite cloud is used.

## Install
Copy `GameData/BDNukes` into your KSP `GameData` folder.

## Building
```
cd src
dotnet build -c Release
```
The project expects the repo to sit inside your KSP folder (`<KSP>/BDNukes`). Otherwise pass `-p:KSPDir="C:\path\to\Kerbal Space Program"` or set the `KSPDIR` environment variable. Add `-p:SkipInstall=true` while KSP is running.
The build writes `BDNukes.dll` to `GameData/BDNukes/Plugins` and copies the mod folder into your KSP install.

To check the strike and interplanetary orbit maths without KSP: `dotnet run -c Release --project tests/StrikeMath`.

To build a release zip: `powershell -ExecutionPolicy Bypass -File tools/package.ps1` → `release/BDNukes-<version>.zip`.

## Layout
```
src/                      C# plugin (fuzes, parachute, procedural models, effects, Harmony patches)
GameData/BDNukes/         distributable mod folder
  Settings.cfg            all tunables
  Parts/                  the weapons
  BulletDefs/             nuclear round and its ammo
  Patches/                Module Manager patches for BDArmory's own nuclear parts
tests/StrikeMath/         standalone checks of the strike orbit maths
tools/package.ps1         release packaging
ckan/BDNukes.netkan       CKAN metadata
docs/                     design contract, roadmap, publishing guide
```

## License
MIT. See [LICENSE](LICENSE). BDNukes contains no third-party assets: every mesh, texture and sound is generated in code.

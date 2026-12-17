# Baked N-body debris

When a moon is shattered, BDNukes can play back a pre-simulated N-body breakup instead of its analytic rocks. The simulation is done offline by RUNA-KSP (a GPU N-body baker, private repo), exported to `GameData/BDNukes/Debris/<Body>.bnbake`, and played back as one object.

## What the player sees
The broken moon turns into 100,000 fragments coloured from the moon's own map, with a glowing molten interior that cools. They spread, wind into a spiral around the planet and settle into a thin disc over the next ~46 days of game time, with the planet's shadow cutting across it. Without the file, the shader bundle, or compute-buffer support, the previous analytic rocks and dust are used. Setting: *Baked N-body moon debris* (`bakedDebris`).

## How it works and what it costs
- The file (26 MB for 100k fragments x 37 snapshots) is read on a worker thread while the fuse burns (about 250 ms), then uploaded once into two GPU buffers.
- `BDNukes/Debris` (own bundle `bdnukes-debris.shaders`, built with `unity/run-unity.ps1 BuildDebris`) reads the two snapshots either side of the current time, advances each fragment along a circular orbit to the exact time, crossfades, colours it and billboards it. Past the last snapshot every fragment keeps orbiting from it.
- CPU per frame is a few uniforms and one `Graphics.DrawProcedural`: measured **0.03 ms on average** (worst 0.2-0.55 ms) in game, against the thousands of per-frame mesh writes the analytic rocks need. Frame time with the debris on screen was the same as without it (see the BAKED probe stage).
- Bake time axis = game seconds since the break (the existing breakup compresses its first 2000 s of drift into 40 s, the baked playback follows the same clock).

## Making a bake
    python bake.py --n 1000000 --heavy 600 --kick 0.6 --export-count 100000 --out Mun.bnbake --asteroids 4000
1,000,000 bodies take about 4 minutes on an RTX 3070 Ti (tracer mode: a few hundred massive clumps do the gravity, the rest are massless tracers with grid viscosity). See the RUNA-KSP README for the physics and parameters. The same run writes `Mun.bnbake.asteroids.json`: final positions and velocities of surviving fragments, for spawning real asteroids (not wired in yet).

## Hybrid bake (chunks + N-body)

The shipped `Mun.bnbake` is a hybrid: 40 solid Voronoi chunks (40% of the fragments, spinning rigid clusters) fly out of a free N-body cloud and dissolve into it, bigger chunks later, then everything winds into a thin ring (1M bodies simulated, 100k exported, 41 snapshots with 14 of them in the first 0.6 time units so the chunk break-up is smooth). See `RUNA-KSP/README-KSP.md` for the command. The in-game format is unchanged.

In-game cost (RTX 3070 Ti, 100k fragments): draw call 0.03 ms CPU per frame; frames 17.0 ms average during break-up and 17.1 ms in the ring, against 37.1 ms during break-up and 18.4-19.9 ms in the ring with the analytic rocks.

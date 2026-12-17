# In-game blast matrix

Repeatable check of every nuke in KSP: each distinct warhead yield (read from the part cfgs by `yields.sh`) is fired in the
air, on land and in the water, and the cloud is photographed at the blast, +5, +30, +60 and +90 s from far enough away (and high enough above the horizon curve) to fit the whole
cloud (distance = 1.0 x cloud height, height ~ 4 km x kt^0.25). Daylight is warped to first; the alert popup is hidden;
clouds use the install's own quality settings (QUALITY=full forces full resolution, 128 steps, adaptive off); aftermath records and craters are cleared between shots, so every shot is a single clean burst.

    KSP_TEST_DIR=~/ksp-copy LAUNCH_CMD='steam -applaunch 220200' tests/InGame/run-matrix.sh
    tests/InGame/run-matrix.sh water -- 5000 50000      # only the water environment, only those yields

Use a **copy** of KSP with BDNukes (the build under test) installed in `GameData`; the script writes `saves/Claude-Test`,
`GameData/ClaudeTest` and `ClaudeTest/`. Output goes to `tests/InGame/out/<time>/index.html` (a contact sheet, parts
listed against their yield) plus the PNGs and `run.log`. Allow ~2 min per yield and environment (21 yields x 3 = about 2 h).

Pieces: `loader/` (a KSP addon that loads the save and runs the probe), `probe/Probe.cs` (stage `M` is the matrix; other
stages are the water, Mun ring, winter, railgun and crater checks used in review), `saves/` (a desert-land and an ocean
start), `report.py`. Reflection is used on BDNukes internals, so a renamed field shows up as a probe error in `run.log`.

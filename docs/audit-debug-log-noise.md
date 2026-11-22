# Audit: Debug.Log noise across BDNukes source

Scope: all `Debug.Log` / `Debug.LogWarning` / `Debug.LogError` / `Debug.LogException` calls under `src/` and `unity/`. Audit only; no source edits.

## Summary

- 176 total occurrences across 50 files.
- Breakdown: `Debug.Log` 68, `Debug.LogWarning` 79, `Debug.LogError` 29, `Debug.LogException` 0.
- Heaviest files: `src/Strike/InterplanetaryDirector.cs` (24), `src/NukeScatterFlatten.cs` (10), `src/NukeRadiationBelt.cs` (9), `src/Strike/ModuleNukeInterplanetary.cs` (8), `src/NukeCraters.cs` (8), `src/NukeCloudClearing.cs` (8), `src/BDNukesLoader.cs` (8), `src/Strike/NukeStrikeGuidance.cs` (7), `src/NukeSettings.cs` (7).

## Counts per file

| File | Total | Log | Warn | Error |
|---|---:|---:|---:|---:|
| src/Strike/InterplanetaryDirector.cs | 24 | 7 | 13 | 4 |
| src/NukeScatterFlatten.cs | 10 | 5 | 5 | 0 |
| src/NukeRadiationBelt.cs | 9 | 4 | 3 | 2 |
| src/Strike/ModuleNukeInterplanetary.cs | 8 | 6 | 2 | 0 |
| src/NukeCraters.cs | 8 | 4 | 3 | 1 |
| src/NukeCloudClearing.cs | 8 | 4 | 4 | 0 |
| src/BDNukesLoader.cs | 8 | 2 | 0 | 6 |
| src/Strike/NukeStrikeGuidance.cs | 7 | 3 | 2 | 2 |
| src/NukeSettings.cs | 7 | 3 | 3 | 1 |
| src/NukeWorldEffects.cs | 6 | 0 | 6 | 0 |
| src/NukeVolumetric.cs | 5 | 2 | 3 | 0 |
| src/NukeCinematic.cs | 5 | 3 | 1 | 1 |
| unity/Assets/Editor/BDNukesBuild.cs | 5 | 5 | 0 | 0 |
| src/NukeRadiationWave.cs | 4 | 1 | 2 | 1 |
| src/NukeWeather.cs | 3 | 1 | 2 | 0 |
| src/NukeScale.cs | 3 | 2 | 1 | 0 |
| src/NukeReplay.cs | 3 | 1 | 1 | 1 |
| src/NukeBallisticCutoff.cs | 3 | 1 | 1 | 1 |
| src/ModuleNukeYieldSelector.cs | 3 | 0 | 3 | 0 |
| src/Strike/NukeStrikePlanner.cs | 2 | 0 | 2 | 0 |
| src/Strike/NukeStrike.cs | 2 | 1 | 1 | 0 |
| src/NukeWaterWaves.cs | 2 | 2 | 0 | 0 |
| src/NukeRadiation.cs | 2 | 1 | 0 | 1 |
| src/NukePersistence.cs | 2 | 1 | 1 | 0 |
| src/NukeExhaustTrim.cs | 2 | 1 | 1 | 0 |
| src/NukeEMPFix.cs | 2 | 1 | 0 | 1 |
| src/NukeDistantView.cs | 2 | 1 | 1 | 0 |
| src/NukeCinematicCamera.cs | 2 | 0 | 2 | 0 |
| src/NukeAssets.cs | 2 | 0 | 2 | 0 |
| src/NukeAlert.cs | 2 | 0 | 2 | 0 |
| src/ModuleProceduralModel.cs | 2 | 0 | 1 | 1 |
| src/ModuleNukePlume.cs | 2 | 2 | 0 | 0 |
| src/ModuleNukeFuze.cs | 2 | 0 | 1 | 1 |
| src/ModuleNukeDemolitionCharge.cs | 2 | 0 | 1 | 1 |
| src/ModuleBombBay.cs | 2 | 0 | 2 | 0 |
| unity/Assets/Editor/BDNukesWaterTest.cs | 1 | 0 | 0 | 1 |
| unity/Assets/Editor/BDNukesSimImport.cs | 1 | 1 | 0 | 0 |
| src/Strike/ModuleNukeStrikeVehicle.cs | 1 | 0 | 1 | 0 |
| src/NukeVEGuard.cs | 1 | 0 | 1 | 0 |
| src/NukeSettingsWindow.cs | 1 | 0 | 0 | 1 |
| src/NukeRangeOverlay.cs | 1 | 0 | 1 | 0 |
| src/NukeMirvRelease.cs | 1 | 1 | 0 | 0 |
| src/NukeFootprint.cs | 1 | 1 | 0 | 0 |
| src/NukeFirestorm.cs | 1 | 1 | 0 | 0 |
| src/NukeBlastClamp.cs | 1 | 0 | 1 | 0 |
| src/ModuleNukeInterceptor.cs | 1 | 0 | 0 | 1 |
| src/ModuleNukeGunTrigger.cs | 1 | 0 | 1 | 0 |
| src/ModuleMIRVBus.cs | 1 | 0 | 1 | 0 |
| src/ModuleColdLaunch.cs | 1 | 0 | 1 | 0 |
| src/BDNukesEditorCategory.cs | 1 | 0 | 0 | 1 |

## Categorization

### Spam / high-noise (reduce)
- Per-event/per-frame informational `Debug.Log` in hot paths: `NukeScatterFlatten` (5), `NukeCraters` (4), `NukeCloudClearing` (4), `NukeRadiationBelt` (4), `NukeVolumetric` (2).
- Starlance phase chatter in `InterplanetaryDirector` (7 `Debug.Log` lifecycle messages per strike).
- Editor build logs in `BDNukesBuild` (5) are build-time only but verbose.

### Intentional / keep (but gate)
- `Debug.LogError` on genuine failures (loader, detonation, settings) — keep, but avoid dumping full exceptions in release.
- `Debug.LogWarning` in swallowed catch blocks — keep as best-effort diagnostics (see t19).

### Recommended changes
1. Introduce a single verbose flag (e.g. `BDNukesSettings.VerboseLogging`) and gate all `Debug.Log` informational messages behind it.
2. Convert per-frame/per-loop logs in `NukeScatterFlatten`, `NukeCraters`, `NukeCloudClearing`, `NukeRadiationBelt` to `Debug.LogWarning` only on failure, or remove.
3. Demote Starlance lifecycle `Debug.Log` calls to verbose-only; keep `Error`/`Warning` for failures.
4. In catch blocks, log `e.Message` (not full `e`) unless verbose.
5. Keep editor build logs but prefix with a consistent `[BDNukes]` tag (already mostly consistent).
EOF
echo done
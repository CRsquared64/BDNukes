# Swallowed catch-block audit (t19)

Audit of `catch` blocks that swallow exceptions in `src/`. Audit-only; no gameplay changes. Risk levels: **High** (masks real failures / silent correctness bugs), **Medium** (masks optional-feature failures but degrades gracefully), **Low** (best-effort cleanup / parsing fallback).

## Reflection / type-lookup sites (prioritized)

| Site | Risk | Notes | Recommended fix |
|---|---|---|---|
| `src/NukeScatterFlatten.cs:108-112` `FindType` | High | Swallows `Exception` while probing loaded assemblies for Parallax types. Masks `TypeLoadException`/`ReflectionTypeLoadException` that indicate a broken Parallax install. | Log at Debug level with assembly + type name; rethrow only fatal. Keep best-effort probe. |
| `src/NukeScatterFlatten.cs:345-351` `Release` | Medium | Swallows during quad release; could hide state corruption. | Log warning with quad/body; guard nulls explicitly. |
| `src/NukeRangeOverlay.cs:395-403` `AimPoint` (MissileFire reflection) | Medium | Swallows around reflection `GetField`/`GetValue` on MissileFire; masks BDArmory API drift. | Catch `Exception` and `Debug.LogWarning` once; cache failure. |

## GL cleanup (best-effort, document only)

| Site | Risk | Notes |
|---|---|---|
| `src/NukeAlert.cs:397` | Low | GL.End/PopMatrix cleanup. |
| `src/NukeRadiationBelt.cs:517` | Low | GL cleanup. |
| `src/NukeRadiationWave.cs:375` | Low | GL cleanup. |
| `src/NukeRangeOverlay.cs:402,444` | Low | GL cleanup inside aim overlay. |

Best-effort retained; document as intentional.

## Parsing / fallback sites

| Site | Risk | Notes | Recommended fix |
|---|---|---|---|
| `src/ModuleNukePlume.cs:170` | Low | Thrust field lookup fallback sets null. | Keep; optionally log. |
| `src/NukeBallisticCutoff.cs:351` | Low | bda fallback. | Keep. |
| `src/Strike/InterplanetaryDirector.cs:51,138` | Low | Guid parse fallback. | Keep; use `Guid.TryParse`. |
| `src/Strike/ModuleNukeInterplanetary.cs:167` | Low | AudioClip load fallback. | Keep. |
| `src/Strike/NukeStrikeGuidance.cs:353` | Low | Returns true on failure. | Document intent. |
| `src/NukeScale.cs:102` | Medium | Swallows pressure sampling failure in `AirDepth`; could mask bad body data and silently use default. | Log warning with body name once; cache sentinel. |

## Terrain / sampling sites

| Site | Risk | Notes |
|---|---|---|
| `src/NukeCinematic.cs:1475` | Medium | Swallows terrain sampling exceptions in lowest-ground calc. | Log warning once; keep fallback. |
| `src/NukeRadiationWave.cs:204` | Low | `continue` on vessel pos failure. | Keep. |

## Optional feature / reflection invoke

| Site | Risk | Notes |
|---|---|---|
| `src/NukeCloudClearing.cs:346` | Low | `loaderUnload.Invoke` best-effort. | Keep; log on failure. |
| `src/NukeRangeOverlay.cs:74,139` | Low | Returns false/"" on failure. | Keep. |

## Recommendation summary
- Convert high-risk reflection/type-lookup swallows to logged (Debug.LogWarning) best-effort with one-shot guards.
- Replace Guid/parse swallows with `TryParse`.
- Leave GL-cleanup swallows as-is (documented intentional).
- No gameplay behavior changes in this audit.

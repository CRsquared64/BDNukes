using KSP.UI.Screens;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// Stock toolbar (ApplicationLauncher) button in flight, with a procedurally drawn trefoil, that opens an IMGUI
    /// window for the quality preset, the main toggles and sliders, and a fallout dosimeter. Edits change the live
    /// settings and apply to new detonations; "Save" writes them to GameData/BDNukes/PluginData/Settings.cfg.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    [DefaultExecutionOrder(31999)] // apply screenshot speed after the camera and before the effects clock
    internal partial class NukeSettingsWindow : MonoBehaviour
    {
        const string LockId = "BDNukesSettingsWindow";
        static Rect rect = new Rect(260f, 90f, 420f, 10f);
        static readonly string[] Qualities = { "Low", "Medium", "High", "Ultra", "Custom" };

        static readonly NukeSettings Defaults = new NukeSettings();
        readonly System.Collections.Generic.HashSet<string> expanded = new System.Collections.Generic.HashSet<string>();
        GUIStyle sectionStyle, tagStyle;

        ApplicationLauncherButton button;
        Texture2D icon;
        bool show, uiHidden, locked;
        Vector2 scroll;
        string status = "";
        float statusUntil;
        int windowId;

        void Awake()
        {
            windowId = GetInstanceID();
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(RemoveButton);
            GameEvents.onHideUI.Add(OnHideUI);
            GameEvents.onShowUI.Add(OnShowUI);
        }

        void Start()
        {
            if (ApplicationLauncher.Ready) AddButton();
        }

        void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(RemoveButton);
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);
            StopTestAim();
            RestoreRate();
            RemoveButton(GameScenes.FLIGHT);
            SetLock(false);
            if (icon != null) Destroy(icon);
        }

        void OnHideUI() { uiHidden = true; }
        void OnShowUI() { uiHidden = false; }

        void AddButton()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            if (icon == null) icon = NukeAssets.MakeTrefoilIcon(38, new Color(0.88f, 0.88f, 0.88f, 1f));
            button = ApplicationLauncher.Instance.AddModApplication(() => show = true, () => show = false,
                null, null, null, null, ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW, icon);
        }

        void RemoveButton(GameScenes scene)
        {
            if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
            button = null;
        }

        void SetLock(bool on)
        {
            if (on == locked) return;
            locked = on;
            if (on) InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, LockId);
            else InputLockManager.RemoveControlLock(LockId);
        }

        void OnGUI()
        {
            if (!show || uiHidden)
            {
                SetLock(false);
                return;
            }
            GUI.skin = HighLogic.Skin;
            rect = GUILayout.Window(windowId, rect, DrawWindow, "BDNukes", GUILayout.Width(420f));
            rect.x = Mathf.Clamp(rect.x, 0f, Mathf.Max(0f, Screen.width - rect.width));
            rect.y = Mathf.Clamp(rect.y, 0f, Mathf.Max(0f, Screen.height - rect.height));
            Vector2 mouse = Event.current.mousePosition;
            SetLock(rect.Contains(mouse));
        }

        void DrawWindow(int id)
        {
            var s = NukeSettings.Current;
            if (sectionStyle == null)
            {
                sectionStyle = new GUIStyle(HighLogic.Skin.button) { alignment = TextAnchor.MiddleLeft };
                tagStyle = new GUIStyle(HighLogic.Skin.label) { alignment = TextAnchor.MiddleRight, fontSize = 11 };
                tagStyle.normal.textColor = new Color(0.65f, 0.82f, 0.86f);
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Cinematic")) Preset(s, NukePreset.Cinematic);
            if (GUILayout.Button("Performance")) Preset(s, NukePreset.Performance);
            if (GUILayout.Button("Realistic")) Preset(s, NukePreset.Realistic);
            GUILayout.EndHorizontal();
            GUILayout.Label("Wide shots and slow motion  /  Lighter effects  /  Full push");
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(Mathf.Min(495f, Screen.height * 0.60f)));
            if (Section("Test scenarios")) DrawScenarios(s);
            if (Section("Graphics quality")) DrawGraphics(s);
            if (Section("Burst effects")) DrawEffects(s);
            if (Section("Volumetric clouds")) DrawClouds(s);
            if (Section("Atmosphere and physics")) DrawAtmosphere(s);
            if (Section("Terrain craters")) DrawTerrain(s);
            if (Section("Aftermath")) DrawAftermath();
            if (Section("World damage")) DrawWorld(s);
            if (Section("Detonation alert")) DrawAlert(s);
            if (Section("Fallout radiation")) DrawFallout(s);
            if (Section("Player tools")) DrawTools(s);
            s.Validate();
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save"))
            {
                bool ok = s.Save();
                NukeAssets.RebuildTextures();
                Status(ok ? "Saved to PluginData/Settings.cfg" : "Save failed (see the log)");
            }
            if (GUILayout.Button("Revert"))
            {
                NukeSettings.Reload();
                NukeAssets.RebuildTextures();
                Status("Reloaded from file");
            }
            if (GUILayout.Button("Close"))
            {
                show = false;
                if (button != null) button.SetFalse(false);
            }
            GUILayout.EndHorizontal();
            if (Time.realtimeSinceStartup < statusUntil) GUILayout.Label(status);
            else GUILayout.Label("Burst effects apply to new detonations. No restart needed.");
            GUI.DragWindow();
        }

        void Preset(NukeSettings s, NukePreset preset)
        {
            s.ApplyPreset(preset);
            Status(preset + " applied. Save to keep these settings.");
        }

        bool Section(string name)
        {
            GUILayout.Space(3f);
            bool open = expanded.Contains(name);
            if (GUILayout.Button((open ? "  −   " : "  +   ") + name, sectionStyle, GUILayout.Height(26f)))
            {
                if (open) expanded.Remove(name);
                else expanded.Add(name);
            }
            return open;
        }

        bool ResetSection()
        {
            if (!GUILayout.Button("Reset section to defaults")) return false;
            Status("Section defaults restored.");
            return true;
        }

        void DrawGraphics(NukeSettings s)
        {
            TaggedLabel("Particle quality", Performance);
            int q = GUILayout.Toolbar((int)s.quality, Qualities);
            if (q != (int)s.quality)
            {
                // picking Custom brings back the saved custom values; only editing a value under a preset
                // (below) starts a new custom set from that preset
                s.quality = (NukeQuality)q;
                s.ApplyQuality();
            }

            // the preset-driven values: editing one switches to Custom
            var v = s.QualityValues;
            bool capDetail = Toggle("Cap detail billows", v.capDetail, Performance);
            bool collars = Toggle("Stem collars", v.stemCollars, Performance);
            bool rings = Toggle("Condensation rings", v.condensationRings, Performance);
            bool wilson = Toggle("Wilson cloud", v.wilsonCloud, Performance);
            bool aurora = Toggle("Artificial aurora", v.artificialAurora, Performance);
            bool fallout = Toggle("Fallout plume", v.falloutCloud, Performance);
            bool lightning = Toggle("Lightning in big clouds", v.lightning, Performance);
            bool scorch = Toggle("Scorched ground", v.scorchMarks, Performance);
            bool fires = Toggle("Lingering fires", v.lingeringFires, Performance);
            bool shadows = Toggle("Light shadows", v.lightShadows, Performance);
            float density = Slider("Particle density", v.particleDensity, 0.1f, 4f, "0.00", Performance);
            float texScale = Slider("Texture scale (on Save)", v.textureScale, 0.5f, 2f, "0.0", Performance);
            float lodStr = Slider("Burst LOD strength", v.lodStrength, 0f, 1.5f, "0.00", Performance);
            // snap to 100s only when the slider moves, so a cfg value like 9050 isn't rewritten every frame
            float maxPf = Slider("Max particles per burst", v.maxParticles, 500f, 30000f, "0", Performance);
            int maxP = maxPf == v.maxParticles ? v.maxParticles : Mathf.RoundToInt(maxPf / 100f) * 100;
            if (capDetail != v.capDetail || collars != v.stemCollars || rings != v.condensationRings || wilson != v.wilsonCloud
                || aurora != v.artificialAurora || fallout != v.falloutCloud || lightning != v.lightning || scorch != v.scorchMarks
                || fires != v.lingeringFires || shadows != v.lightShadows || !Mathf.Approximately(density, v.particleDensity)
                || !Mathf.Approximately(texScale, v.textureScale) || !Mathf.Approximately(lodStr, v.lodStrength) || maxP != v.maxParticles)
            {
                var c = s.BeginCustom();
                c.capDetail = capDetail; c.stemCollars = collars; c.condensationRings = rings; c.wilsonCloud = wilson;
                c.artificialAurora = aurora; c.falloutCloud = fallout; c.lightning = lightning; c.scorchMarks = scorch;
                c.lingeringFires = fires; c.lightShadows = shadows; c.particleDensity = density; c.textureScale = texScale;
                c.lodStrength = lodStr; c.maxParticles = maxP;
                s.Validate();
                s.ApplyQuality();
            }
            if (ResetSection())
            {
                s.quality = Defaults.quality;
                s.custom = Defaults.custom.Clone();
                s.ApplyQuality();
            }
        }

        void DrawEffects(NukeSettings s)
        {
            s.enabled = Toggle("Cinematic effect enabled", s.enabled, Visual);
            s.replaceStockVisuals = Toggle("Hide BDArmory's stock nuke visuals", s.replaceStockVisuals, Visual);
            s.magneticStreamers = Toggle("Magnetic field streamers", s.magneticStreamers, Visual);
            s.burstLOD = Toggle("Burst LOD (many detonations)", s.burstLOD, Performance);
            s.groundAfterglow = Toggle("Ground afterglow", s.groundAfterglow, Visual);
            s.precursorDust = Toggle("Ground shock and arrival dust", s.precursorDust, Performance);
            s.debrisTrails = Toggle("Debris smoke trails and arrival grit", s.debrisTrails, Performance);
            s.craftScorch = Toggle("Flash scorches nearby craft", s.craftScorch, Visual);
            s.distantView = Toggle("Show distant bursts in orbit", s.distantView, Visual);
            if (!NukeAftermath.Enabled) s.waterWaves = Toggle("Waves and ocean shock rings", s.waterWaves, Gameplay);
            else GUILayout.Label("Aftermath controls waves for this save.");
            s.sizeScale = Slider("Size scale", s.sizeScale, 0.25f, 3f, "0.00", Visual);
            s.cloudHeightScale = Slider("Cloud height scale", s.cloudHeightScale, 0.2f, 2f, "0.00", Visual);
            s.cloudRiseTime = Slider("Cloud rise time (s)", s.cloudRiseTime, 10f, 600f, "0", Visual);
            s.cloudLifetime = Slider("Cloud lifetime (s)", s.cloudLifetime, 30f, 1800f, "0", Performance);
            s.windSpeed = Slider("Wind speed (m/s)", s.windSpeed, 0f, 40f, "0.0", Gameplay);
            s.scorchLifetime = Slider("Scorch lifetime (s)", s.scorchLifetime, 60f, 7200f, "0", Performance);
            s.fireDuration = Slider("Fire duration (s)", s.fireDuration, 10f, 900f, "0", Performance);
            s.screenFlash = Slider("Screen flash", s.screenFlash, 0f, 1f, "0.00", Visual);
            s.screenTint = Slider("Bloom and sky tint", s.screenTint, 0f, 2f, "0.00", Visual);
            s.maxScreenFlash = Slider("Combined flash limit", s.maxScreenFlash, 0f, 1f, "0.00", Visual);
            s.cameraShake = Slider("Camera shake", s.cameraShake, 0f, 2f, "0.00", Visual);
            s.volume = Slider("Volume", s.volume, 0f, 2f, "0.00", Visual);
            s.volumeRailgun = Slider("Railgun volume", s.volumeRailgun, 0f, 2f, "0.00", Visual);
            s.volumeAftermath = Slider("Aftermath rumble volume", s.volumeAftermath, 0f, 2f, "0.00", Visual);
            s.blastEcho = Toggle("Echo of megaton-class blasts", s.blastEcho, Visual);
            if (ResetSection())
            {
                s.enabled = Defaults.enabled;
                s.replaceStockVisuals = Defaults.replaceStockVisuals;
                s.magneticStreamers = Defaults.magneticStreamers;
                s.burstLOD = Defaults.burstLOD;
                s.groundAfterglow = Defaults.groundAfterglow;
                s.precursorDust = Defaults.precursorDust;
                s.debrisTrails = Defaults.debrisTrails;
                s.craftScorch = Defaults.craftScorch;
                s.distantView = Defaults.distantView;
                s.waterWaves = Defaults.waterWaves;
                s.sizeScale = Defaults.sizeScale;
                s.cloudHeightScale = Defaults.cloudHeightScale;
                s.cloudRiseTime = Defaults.cloudRiseTime;
                s.cloudLifetime = Defaults.cloudLifetime;
                s.windSpeed = Defaults.windSpeed;
                s.scorchLifetime = Defaults.scorchLifetime;
                s.fireDuration = Defaults.fireDuration;
                s.screenFlash = Defaults.screenFlash;
                s.screenTint = Defaults.screenTint;
                s.maxScreenFlash = Defaults.maxScreenFlash;
                s.cameraShake = Defaults.cameraShake;
                s.volume = Defaults.volume;
                s.volumeRailgun = Defaults.volumeRailgun;
                s.volumeAftermath = Defaults.volumeAftermath;
                s.blastEcho = Defaults.blastEcho;
            }
        }

        void DrawClouds(NukeSettings s)
        {
            s.volumetricClouds = Toggle("Raymarched cloud and fireball", s.volumetricClouds, Performance);
            TaggedLabel("Cloud style (New needs the updated shader bundle)", Performance);
            s.cloudStyle = GUILayout.Toolbar(s.cloudStyle, new[] { "Classic", "New (v2)" });
            s.fluidSim = Toggle("Simulated fireball (baked fluid sim)", s.fluidSim, Performance);
            s.velum = Toggle("Condensation veil in humid air", s.velum, Performance);
            s.shockDistortion = Slider("Shock wave light bending", s.shockDistortion, 0f, 3f, "0.00", Performance);
            TaggedLabel("Cloud quality", Performance);
            int vq = GUILayout.Toolbar((int)s.volumetricQuality, Qualities);
            if (vq != (int)s.volumetricQuality)
            {
                // Custom keeps the values as they are now; a preset overwrites them
                s.volumetricQuality = (NukeQuality)vq;
                s.ApplyVolumetricQuality();
            }
            // the preset-driven values: editing one by hand switches to Custom
            bool cloudShadows = Toggle("Cloud shadow on the ground", s.cloudShadows, Performance);
            if (cloudShadows) s.cloudShadowStrength = Slider("Cloud shadow strength", s.cloudShadowStrength, 0f, 1f, "0.00", Visual);
            int volRes = Mathf.RoundToInt(Slider("Cloud resolution (1 full, 2 half, 3 third)", s.volumetricResolution, 1f, 3f, "0", Performance));
            int volSteps = Mathf.RoundToInt(Slider("Raymarch steps (quality)", s.volumetricSteps, 16f, 128f, "0", Performance));
            if (cloudShadows != s.cloudShadows || volRes != s.volumetricResolution || volSteps != s.volumetricSteps)
            {
                s.cloudShadows = cloudShadows; s.volumetricResolution = volRes; s.volumetricSteps = volSteps;
                s.volumetricQuality = NukeQuality.Custom;
            }
            s.adaptivePerformance = Toggle("Adaptive quality (hold the frame rate)", s.adaptivePerformance, Performance);
            s.targetFrameRate = Mathf.Round(Slider("Target frame rate (fps)", s.targetFrameRate, 20f, 144f, "0", Performance));
            GUILayout.Label(NukeFXManager.AdaptiveStatus());
            s.fireballLighting = Toggle("Fireball lights the ground and craft", s.fireballLighting, Performance);
            if (ResetSection())
            {
                s.volumetricClouds = Defaults.volumetricClouds;
                s.fluidSim = Defaults.fluidSim;
                s.velum = Defaults.velum;
                s.shockDistortion = Defaults.shockDistortion;
                s.volumetricQuality = Defaults.volumetricQuality;
                s.cloudShadows = Defaults.cloudShadows;
                s.cloudShadowStrength = Defaults.cloudShadowStrength;
                s.volumetricResolution = Defaults.volumetricResolution;
                s.volumetricSteps = Defaults.volumetricSteps;
                s.adaptivePerformance = Defaults.adaptivePerformance;
                s.targetFrameRate = Defaults.targetFrameRate;
                s.fireballLighting = Defaults.fireballLighting;
                s.ApplyVolumetricQuality();
            }
        }

        void DrawAtmosphere(NukeSettings s)
        {
            s.atmosphericHaze = Toggle("Distance haze on the cloud", s.atmosphericHaze, Visual);
            s.hazeVisibility = Slider("Haze visibility (m)", s.hazeVisibility, 5000f, 200000f, "0", Visual);
            s.weatherLighting = Toggle("Overcast dims the cloud (EVE clouds)", s.weatherLighting, Visual);
            s.cloudClearing = Toggle("Blasts clear EVE clouds", s.cloudClearing, Performance);
            s.nukeImpulseScale = Slider("Blast push on craft (x BDArmory)", s.nukeImpulseScale, 0f, 1f, "0.00", Gameplay);
            s.nukeMaxDeltaV = Slider("Hit speed cap (m/s, 0 = off)", s.nukeMaxDeltaV, 0f, 1000f, "0", Gameplay);
            s.vacuumPhysics = Toggle("Vacuum blast physics", s.vacuumPhysics, Gameplay);
            if (ResetSection())
            {
                s.atmosphericHaze = Defaults.atmosphericHaze;
                s.hazeVisibility = Defaults.hazeVisibility;
                s.weatherLighting = Defaults.weatherLighting;
                s.cloudClearing = Defaults.cloudClearing;
                s.nukeImpulseScale = Defaults.nukeImpulseScale;
                s.nukeMaxDeltaV = Defaults.nukeMaxDeltaV;
                s.vacuumPhysics = Defaults.vacuumPhysics;
            }
        }

        void DrawTerrain(NukeSettings s)
        {
            if (!NukeAftermath.Enabled) s.craters = Toggle("Persistent craters from surface bursts", s.craters, Gameplay);
            else GUILayout.Label("Aftermath controls craters for this save.");
            s.craterScale = Slider("Crater size scale", s.craterScale, 0.25f, 3f, "0.00", Gameplay);
            s.craterPartialRebuild = Toggle("Fast partial terrain rebuild", s.craterPartialRebuild, Performance);
            GUILayout.Label(NukeCraters.Status());
            if (GUILayout.Button("Fill in all craters")) NukeCraters.ClearAll();
            if (ResetSection())
            {
                s.craters = Defaults.craters;
                s.craterScale = Defaults.craterScale;
                s.craterPartialRebuild = Defaults.craterPartialRebuild;
            }
        }

        void DrawAftermath()
        {
            var options = NukeAftermath.Options;
            options.enabled = Toggle("Enable Aftermath for this save", options.enabled, Gameplay);
            if (options.enabled)
            {
                options.weather = Toggle("Winter, storms and ash", options.weather, Performance);
                options.snow = Toggle("Snowfall and ground cover", options.snow, Performance);
                options.waves = Toggle("Tsunamis and sea spray", options.waves, Gameplay);
                options.scars = Toggle("Preserve major craters", options.scars, Gameplay);
                options.ejecta = Toggle("Orbital debris on airless worlds", options.ejecta, Performance);
                options.asteroids = Toggle("Destroy nearby asteroids permanently", options.asteroids, Gameplay);
            }
            GUILayout.Label("Stored with this game. Save and Revert below affect global settings only.");
            if (NukeAftermath.WinterActive(FlightGlobals.currentMainBody))
                GUILayout.Label("A winter is running on " + FlightGlobals.currentMainBody.bodyName + ".");
            if (ResetSection())
            {
                NukeAftermath.Options = new AftermathOptions { chosen = true };
            }
        }

        void DrawWorld(NukeSettings s)
        {
            s.worldDamage = Toggle("Accumulate world damage", s.worldDamage, Gameplay);
            s.megaAftermath = Toggle("Gigaton shock, echoes and ejecta", s.megaAftermath, Visual);
            float scale = Mathf.Log10(s.worldKillScale);
            TaggedLabel("Yield to wreck a world  ·  " + s.worldKillScale.ToString("0.###") + "×", Gameplay);
            float moved = GUILayout.HorizontalSlider(scale, -3f, 3f);
            if (moved != scale) s.worldKillScale = Mathf.Pow(10f, moved);
            s.worldHealDays = Slider("Days for damage to halve", s.worldHealDays, 1f, 200f, "0.##", Gameplay);
            s.paceFarShots = Toggle("Pace far railgun shots (~6 s)", s.paceFarShots, Gameplay);
            s.worldAshSky = Toggle("Ash haze in a damaged world's low sky", s.worldAshSky, Visual);
            s.worldConsequences = Toggle("Career: wrecking a world costs reputation", s.worldConsequences, Gameplay);
            GUILayout.Label("World health");
            GUILayout.Label(NukeWorldHealth.Readout(FlightGlobals.currentMainBody));
            var body = FlightGlobals.currentMainBody;
            if (body != null && NukeWorldDamage.TryGet(body.bodyName, out _) && GUILayout.Button("Reset this world"))
                NukeWorldDamage.Reset(body);
            int damaged = 0; foreach (var dr in NukeWorldDamage.All) damaged++;
            if (damaged > 0)
            {
                if (!confirmRestoreAll) { if (GUILayout.Button("Restore ALL planets and moons (" + damaged + ")")) confirmRestoreAll = true; }
                else
                {
                    GUILayout.Label("Heal every damaged world and bring back every shattered moon?");
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("Yes, restore all")) { NukeWorldDamage.RestoreAll(); confirmRestoreAll = false; }
                    if (GUILayout.Button("Cancel")) confirmRestoreAll = false;
                    GUILayout.EndHorizontal();
                }
            }
            foreach (var wr in NukeWorldDamage.All)
                if (wr.shattered && GUILayout.Button("Watch " + wr.body + "'s breakup and ring in map view")) NukeMoonDebris.Watch(FlightGlobals.GetBodyByName(wr.body));
            if (ResetSection())
            {
                s.worldDamage = Defaults.worldDamage;
                s.megaAftermath = Defaults.megaAftermath;
                s.worldKillScale = Defaults.worldKillScale;
                s.worldHealDays = Defaults.worldHealDays;
                s.paceFarShots = Defaults.paceFarShots;
                s.worldAshSky = Defaults.worldAshSky;
                s.worldConsequences = Defaults.worldConsequences;
            }
        }

        bool confirmRestoreAll;

        void DrawAlert(NukeSettings s)
        {
            s.blastAlert = Toggle("Show the detonation alert window", s.blastAlert, Visual);
            s.blastAlertSound = Toggle("Alert sound", s.blastAlertSound, Visual);
            TaggedLabel("Theme", Visual);
            s.alertTheme = GUILayout.SelectionGrid(Mathf.Clamp(s.alertTheme, 0, 3), new[] { "Classic", "DEFCON", "Geiger", "Minimal" }, 4);
            TaggedLabel("Sound", Visual);
            s.alertSound = GUILayout.SelectionGrid(Mathf.Clamp(s.alertSound, 0, 4), new[] { "Warning", "Launch", "Lock", "Ping", "Crackle" }, 5);
            if (ResetSection())
            {
                s.blastAlert = Defaults.blastAlert;
                s.blastAlertSound = Defaults.blastAlertSound;
                s.alertTheme = Defaults.alertTheme;
                s.alertSound = Defaults.alertSound;
            }
        }

        void DrawFallout(NukeSettings s)
        {
            s.falloutRadiation = Toggle("Radiation hazard (kills kerbals)", s.falloutRadiation, Gameplay);
            s.geigerCounter = Toggle("Geiger counter sound", s.geigerCounter, Visual);
            s.falloutDuration = Slider("Fallout duration (s, 20 kt)", s.falloutDuration, 60f, 3600f, "0", Gameplay);
            DrawDosimeter(s);
            if (ResetSection())
            {
                s.falloutRadiation = Defaults.falloutRadiation;
                s.geigerCounter = Defaults.geigerCounter;
                s.falloutDuration = Defaults.falloutDuration;
            }
        }

        void DrawTools(NukeSettings s)
        {
            bool overlay = Toggle($"Effects-range overlay (Alt+{s.rangeOverlayKey})", NukeRangeOverlay.Shown, Visual);
            if (overlay != NukeRangeOverlay.Shown) NukeRangeOverlay.Toggle();
            s.bakedDebris = Toggle("Baked N-body moon debris (needs GameData/BDNukes/Debris)", s.bakedDebris, Visual);
            s.cinematicCamera = Toggle($"Cinematic camera (Alt+{s.cinematicCameraKey})", s.cinematicCamera, Visual);
            s.cinematicCameraCrewed = Toggle("Include crewed vessels", s.cinematicCameraCrewed, Visual);
            s.cinematicCameraDistance = Slider("Camera distance (cloud sizes)", s.cinematicCameraDistance, 1.5f, 10f, "0.0", Visual);
            s.cinematicCameraOrbitPeriod = Slider("Camera orbit period (s)", s.cinematicCameraOrbitPeriod, 20f, 900f, "0", Visual);
            s.directorMode = Toggle("Director mode: film railgun shots automatically", s.directorMode, Visual);
            s.directorFull = Toggle("Director: full sequence (off = one cut)", s.directorFull, Visual);
            s.cinematicSlowMo = Toggle("Slow motion at the flash (effects only)", s.cinematicSlowMo, Visual);
            s.cinematicSlowMoRate = Slider("Slow motion speed", s.cinematicSlowMoRate, 0.05f, 1f, "0.00", Visual);
            s.cinematicSlowMoTime = Slider("Slow motion duration (s)", s.cinematicSlowMoTime, 0.5f, 20f, "0.0", Visual);
            if (GUILayout.Button($"Replay last detonation (Alt+{s.replayKey}), visuals only"))
            {
                try { Status(NukeCinematic.ReplayLast()); }
                catch (System.Exception e)
                {
                    Debug.LogError("[BDNukes]: Replay failed: " + e);
                    Status("Replay failed (see the log)");
                }
            }
            if (ResetSection())
            {
                if (NukeRangeOverlay.Shown) NukeRangeOverlay.Toggle();
                s.cinematicCamera = Defaults.cinematicCamera;
                s.cinematicCameraCrewed = Defaults.cinematicCameraCrewed;
                s.cinematicCameraDistance = Defaults.cinematicCameraDistance;
                s.cinematicCameraOrbitPeriod = Defaults.cinematicCameraOrbitPeriod;
                s.directorMode = Defaults.directorMode;
                s.directorFull = Defaults.directorFull;
                s.cinematicSlowMo = Defaults.cinematicSlowMo;
                s.cinematicSlowMoRate = Defaults.cinematicSlowMoRate;
                s.cinematicSlowMoTime = Defaults.cinematicSlowMoTime;
            }
        }

        void DrawDosimeter(NukeSettings s)
        {
            var rad = NukeRadiation.Instance;
            float rate = rad != null ? rad.ActiveRate : 0f;
            GUILayout.Label("Dosimeter: " + (s.falloutRadiation ? NukeRadiation.FormatRate(rate) : "off")
                + (NukeFallout.Active.Count > 0 ? $"  ({NukeFallout.Active.Count} fallout field{(NukeFallout.Active.Count == 1 ? "" : "s")})" : ""));
            var v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            var crew = v.GetVesselCrew();
            for (int i = 0; i < crew.Count; i++)
            {
                float d = NukeRadiation.DoseOf(crew[i]);
                string state = d >= s.lethalDose ? "lethal" : d >= s.sicknessDose ? "radiation sickness" : "ok";
                GUILayout.Label($"  {crew[i].displayName}: {NukeRadiation.FormatDose(d)} ({state})");
            }
            GUILayout.Label($"  Sickness at {s.sicknessDose:0.#} Sv, death at {s.lethalDose:0.#} Sv");
        }

        void Status(string msg)
        {
            status = msg;
            statusUntil = Time.realtimeSinceStartup + 4f;
        }

        const string Performance = "Performance", Visual = "Visual", Gameplay = "Gameplay";

        void Tag(string cost) => GUILayout.Label(cost, tagStyle, GUILayout.Width(84f));

        void TaggedLabel(string label, string cost)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label);
            Tag(cost);
            GUILayout.EndHorizontal();
        }

        bool Toggle(string label, bool value, string cost)
        {
            GUILayout.BeginHorizontal();
            bool result = GUILayout.Toggle(value, " " + label, GUILayout.ExpandWidth(true));   // fills the row so the cost tag sits at its right edge, not over the label
            Tag(cost);
            GUILayout.EndHorizontal();
            return result;
        }

        float Slider(string label, float value, float min, float max, string fmt, string cost)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.ExpandWidth(true));
            GUILayout.Label(value.ToString(fmt), GUILayout.Width(58f));
            Tag(cost);
            GUILayout.EndHorizontal();
            // a cfg value outside the slider's range is kept unless the slider is actually moved
            float shown = Mathf.Clamp(value, min, max);
            float r = GUILayout.HorizontalSlider(shown, min, max);
            return r == shown ? value : r;
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    internal partial class NukeSettingsWindow
    {
        static readonly string[] Tests = { "Burst", "Railgun", "World", "Asteroid" };
        static readonly string[] Bursts = { "Air", "Land", "Water" };
        static readonly string[] Speeds = { "Normal", "Slow", "Freeze" };
        static readonly float[] Yields = { 1, 10, 20, 100, 1000, 10000, 50000, 100000, 1e6f, 1e7f, 1e8f, 1e9f };
        static readonly string[] YieldLabels = Array.ConvertAll(Yields, ModuleNukeYieldSelector.FormatYield);
        int test, burst, yieldIndex = 2, speed;
        float distanceKm = 6, damagePercent = 10;
        bool threat, step;
        CelestialBody railBody;
        ModuleNukeRailgun aiming;
        StrikeTarget aimPoint;
        float aimDeadline, aimKt;
        string armed;
        Vessel armedVessel;
        float confirmUntil;
        Action pending;
        float? savedRate;

        void DrawScenarios(NukeSettings s)
        {
            GUILayout.Label("Tests can destroy vessels and change this save. Make a backup first.");
            DrawSpeed(s);
            var v = FlightGlobals.ActiveVessel;
            if (aiming != null)
            {
                GUILayout.Label($"Aiming at {aimPoint.name} for a {ModuleNukeYieldSelector.FormatYield(aimKt)} shot.");
                if (GUILayout.Button("Cancel shot")) StopTestAim();
                return;
            }
            if (!FlightGlobals.ready || v == null || v.mainBody == null || v.packed)
            {
                GUILayout.Label("Select a loaded vessel and leave on-rails warp.");
                return;
            }
            int tab = GUILayout.Toolbar(test, Tests);
            if (tab != test) armed = null;
            test = tab;
            if (test <= 1)
            {
                TaggedLabel("Yield", Gameplay);
                yieldIndex = GUILayout.SelectionGrid(yieldIndex, YieldLabels, 4);
            }
            float kt = Yields[yieldIndex];
            string yieldName = YieldLabels[yieldIndex];
            var body = v.mainBody;
            switch (test)
            {
                case 0:
                    TaggedLabel("Burst type", Gameplay);
                    burst = GUILayout.Toolbar(burst, Bursts);
                    distanceKm = Slider("Distance ahead (km)", distanceKm, 1, 50, "0.0", Gameplay);
                    var kind = (NukeTestScenarios.Burst)burst;
                    string reason = NukeTestScenarios.BurstPoint(v, kind, distanceKm * 1000, kt, out var point);
                    if (reason == null)
                        GUILayout.Label($"{NukeStrikeMath.LatLon(body.GetLatitude(point), body.GetLongitude(point))}  ·  {body.GetAltitude(point):0} m ASL");
                    ScenarioButton($"{kind} burst · {yieldName} at {distanceKm:0.0} km", reason, () =>
                    {
                        // Recompute after any floating-origin shift between the click and Update.
                        string blockedHere = NukeTestScenarios.BurstPoint(v, kind, distanceKm * 1000, kt, out var here);
                        if (blockedHere != null) { Status(blockedHere); return; }
                        NukeTestScenarios.Detonate(here, kt);
                        Status($"{kind} burst · {yieldName}");
                    });
                    break;
                case 1:
                    DrawRailBody(body);
                    string why = NukeTestScenarios.RailgunTarget(v, railBody, out var gun, out var target);
                    GUILayout.Label("Aims at the facing surface. Close the strike planner before firing.");
                    ScenarioButton($"Fire {yieldName} at {railBody.bodyName}", why, () =>
                    {
                        aiming = gun;
                        aimPoint = target;
                        aimKt = kt;
                        aimDeadline = Time.realtimeSinceStartup + 150f;
                    });
                    break;
                case 2:
                    GUILayout.Label(NukeWorldHealth.Readout(body));
                    damagePercent = Mathf.Round(Slider("Add damage (%)", damagePercent, 1f, 100f, "0", Gameplay));
                    string blocked = !s.worldDamage ? "Enable world damage first." :
                        NukeWorldDamage.Threshold(body) <= 0 ? "This body cannot take damage." :
                        NukeWorldDamage.TryGet(body.bodyName, out var record) && record.shattered ? "This moon has already shattered." : null;
                    ScenarioButton($"Add {damagePercent:0}% damage to {body.bodyName}", blocked, () => NukeWorldDamage.TestAdd(body, damagePercent / 100d));
                    if (NukeWorldDamage.CanShatter(body))
                        ScenarioButton("Shatter " + body.bodyName, blocked, () => NukeWorldDamage.TestShatter(body));
                    break;
                case 3:
                    threat = Toggle("Put asteroid on an impact course", threat, Gameplay);
                    string unavailable = NukeTestScenarios.AsteroidCheck(v, out _);
                    ScenarioButton($"Spawn class C above {body.bodyName} · " + (threat ? "impact" : "orbit"), unavailable,
                        () => Status(NukeTestScenarios.SpawnAsteroid(v, threat)));
                    break;
            }
            if (ResetSection())
            {
                test = burst = speed = 0;
                yieldIndex = 2;
                distanceKm = 6;
                damagePercent = 10;
                railBody = null;
                step = threat = false;
                armed = null;
                s.photoModeSlowRate = Defaults.photoModeSlowRate;
            }
        }

        void DrawRailBody(CelestialBody body)
        {
            var choices = new List<CelestialBody> { body };
            foreach (var b in FlightGlobals.Bodies)
                if (b != null && b != body && b.referenceBody == body) choices.Add(b);
            int index = Math.Max(0, choices.IndexOf(railBody));
            GUILayout.BeginHorizontal();
            if (choices.Count > 1 && GUILayout.Button("<", GUILayout.Width(32))) index = (index + choices.Count - 1) % choices.Count;
            GUILayout.Label("Target  ·  " + choices[index].bodyName);
            Tag(Gameplay);
            if (choices.Count > 1 && GUILayout.Button(">", GUILayout.Width(32))) index = (index + 1) % choices.Count;
            GUILayout.EndHorizontal();
            railBody = choices[index];
        }

        void ScenarioButton(string label, string reason, Action run)
        {
            var vessel = FlightGlobals.ActiveVessel;
            bool confirm = armed == label && armedVessel == vessel && Time.realtimeSinceStartup < confirmUntil;
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && reason == null && pending == null;
            if (GUILayout.Button((confirm ? "Confirm · " : "") + label, GUILayout.Height(30)))
            {
                if (confirm)
                {
                    pending = run; // dispatch outside IMGUI, even when the event destroys the active vessel
                    armed = null;
                }
                else
                {
                    armedVessel = vessel;
                    armed = label;
                    confirmUntil = Time.realtimeSinceStartup + 5;
                }
            }
            GUI.enabled = wasEnabled;
            if (reason != null) GUILayout.Label(reason);
        }

        void DrawSpeed(NukeSettings s)
        {
            TaggedLabel("Screenshot speed · effects only", Visual);
            if (NukeFXManager.Existing != null && NukeFXManager.FxRate != NukeFXManager.CinematicRate)
            {
                GUILayout.Label("Cycle Alt+F7 back to normal to use these controls.");
                return;
            }
            GUILayout.BeginHorizontal();
            speed = GUILayout.Toolbar(speed, Speeds);
            if (GUILayout.Button("Step frame")) { speed = 2; step = true; }
            GUILayout.EndHorizontal();
            if (speed == 1) s.photoModeSlowRate = Slider("Slow speed", s.photoModeSlowRate, 0.01f, 1f, "0.00", Visual);
        }

        void Update()
        {
            if (!show || !expanded.Contains("Test scenarios"))
            {
                if (aiming != null) StopTestAim();
                pending = null;
                armed = null;
                speed = 0;
                step = false;
                return;
            }
            try
            {
                var run = pending;
                pending = null;
                if (run != null)
                {
                    if (FlightGlobals.ready && armedVessel != null && armedVessel == FlightGlobals.ActiveVessel && !armedVessel.packed) run();
                    else Status("Test cancelled. Active vessel unavailable.");
                }
                if (aiming != null) UpdateTestAim();
            }
            catch (Exception e)
            {
                StopTestAim();
                Debug.LogError("[BDNukes]: Test scenario failed: " + e);
                Status("Test failed (see the log).");
            }

            // Override only for the effects tick and the cloud's LateUpdate. Keep the camera's own easing intact.
            if (speed == 0 || NukeFXManager.Existing == null) return;
            if (NukeSettings.AltKeyDown(KeyCode.F7) || NukeFXManager.FxRate != NukeFXManager.CinematicRate)
            {
                speed = 0;
                step = false;
                return;
            }
            savedRate = NukeFXManager.CinematicRate;
            NukeFXManager.CinematicRate = speed == 1 ? NukeSettings.Current.photoModeSlowRate : step ? 1f : 0f;
            step = false;
        }

        void LateUpdate() => RestoreRate();

        void RestoreRate()
        {
            if (savedRate.HasValue) NukeFXManager.CinematicRate = savedRate.Value;
            savedRate = null;
        }

        void UpdateTestAim()
        {
            var v = FlightGlobals.ActiveVessel;
            var weapon = (IStrikeWeapon)aiming;
            var aimer = (IStrikeAimer)aiming;
            string reason = null;
            if (v == null || v != armedVessel || v.packed || aiming.vessel != v) reason = "Active vessel changed.";
            else if (Time.realtimeSinceStartup > aimDeadline) reason = "Alignment timed out.";
            else if (!aimPoint.Valid || !aimPoint.body.hasSolidSurface) reason = "Target lost.";
            else if (weapon.CanReach(aimPoint, out reason, out _))
            {
                aimer.AimAt(aimPoint);
                if (!aimer.Aiming) return;
                aiming.yieldOverrideKt = aimKt;
                try { weapon.Launch(aimPoint, out reason); }
                finally { if (aiming.IsReady) aiming.yieldOverrideKt = 0f; }
            }
            StopTestAim();
            Status(reason);
        }

        void StopTestAim()
        {
            if (aiming != null) aiming.StopAiming();
            aiming = null;
            aimPoint = default;
        }
    }
}

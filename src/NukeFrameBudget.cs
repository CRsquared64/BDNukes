using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// Frame-time budget for big effects. <see cref="Mark"/> opens a 60 s window (a blast, a world-damage event, a shattered moon);
    /// when it closes the average, 95th percentile and worst frame and the count of frames over the budget are written to the log
    /// ("[BDNukes]: Frame budget ..."), so each release can be compared and hitches show up as numbers rather than impressions.
    /// Costs a couple of float operations per frame while a window is open and nothing otherwise.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class NukeFrameBudget : MonoBehaviour
    {
        /// <summary>A frame slower than this (ms) counts as a hitch.</summary>
        public const float BudgetMs = 50f;
        const float WindowSeconds = 60f;
        const float Settle = 1f;   // the first second after the event is allowed to spike

        class Window { public string label; public float t0; public readonly List<float> ms = new List<float>(4096); public string spikes = ""; public int nSpikes; }
        static readonly List<Window> open = new List<Window>();
        /// <summary>The last report written, for tests that read it back.</summary>
        public static string LastReport = "";
        /// <summary>Frames that end before this time (Time.realtimeSinceStartup) are not counted: a test that takes a screenshot stalls the frame it is taken in, which is the test's cost, not the mod's.</summary>
        public static float IgnoreUntil;

        public static void Mark(string label)
        {
            if (open.Count > 8) return;
            open.Add(new Window { label = label, t0 = Time.realtimeSinceStartup });
        }

        void Update()
        {
            if (open.Count == 0) return;
            float now = Time.realtimeSinceStartup, dt = Time.unscaledDeltaTime * 1000f;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var w = open[i];
                if (now - dt * 0.001f - w.t0 >= Settle && now > IgnoreUntil)
                {
                    w.ms.Add(dt);
                    if (dt > BudgetMs && w.nSpikes++ < 6) w.spikes += $" +{now - w.t0:0.0}s:{dt:0}ms"; // when the hitches happened, to tell what caused them
                } // the whole frame must lie after the settle time, so a stall during it is not counted
                if (now - w.t0 >= WindowSeconds + Settle) { Report(w); open.RemoveAt(i); }
            }
        }

        void OnDestroy()
        {
            // leaving the scene closes whatever was running, so short sessions still report
            foreach (var w in open) Report(w);
            open.Clear();
        }

        static void Report(Window w)
        {
            if (w.ms.Count < 10) return;
            var sorted = new List<float>(w.ms); sorted.Sort();
            float sum = 0f; int over = 0;
            foreach (var m in w.ms) { sum += m; if (m > BudgetMs) over++; }
            LastReport = $"{w.label}: {w.ms.Count} frames, avg {sum / w.ms.Count:0.0} ms, p95 {sorted[(int)(sorted.Count * 0.95f)]:0.0} ms, worst {sorted[sorted.Count - 1]:0.0} ms, {over} over {BudgetMs:0} ms" + (w.spikes.Length > 0 ? " (at" + w.spikes + ")" : "");
            Debug.Log("[BDNukes]: Frame budget " + LastReport);
        }
    }
}

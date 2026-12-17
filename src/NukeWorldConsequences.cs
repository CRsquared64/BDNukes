using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// What a damaged world means for the people on it (needs worldDamage):
    ///   - the Kerbals notice: a message when a world passes into a worse stage, and one when it recovers a stage;
    ///   - the low sky of a damaged world is hazy with ash (worldAshSky), thicker at each stage and gone above the weather;
    ///   - in career (worldConsequences) every stage a world drops into costs reputation, more for a shattered moon.
    /// Stage changes are seen by polling the ledger, so a blast, a load and a warp all report the same way.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class NukeWorldConsequences : MonoBehaviour
    {
        static readonly string[] StageName = { "untouched", "scarred", "fractured", "molten", "shattered" };
        // reputation lost on first reaching each stage (0 = scarred does not count)
        static readonly float[] RepCost = { 0f, 0f, 20f, 60f, 150f };
        static readonly string[] Reaction =
        {
            "",
            "Mission Control: {0} now carries ground-zero scars visible from orbit.",
            "Mission Control: magma cracks are spreading across {0}. Crews on the surface report tremors.",
            "Mission Control: {0} is molten across its surface and its air is burning away. Evacuate everything you can.",
            "Mission Control: {0} is gone. Its debris is settling into a ring.",
        };

        readonly Dictionary<string, int> seen = new Dictionary<string, int>();
        float nextPoll;
        bool primed;

        void Update()
        {
            var s = NukeSettings.Current;
            if (!s.worldDamage) return;
            AshSky(s);
            if (Time.realtimeSinceStartup < nextPoll) return;
            nextPoll = Time.realtimeSinceStartup + 2f;
            foreach (var r in NukeWorldDamage.All)
            {
                var b = FlightGlobals.Bodies.Find(x => x.bodyName == r.body);
                if (b == null) continue;
                int st = NukeWorldDamage.Stage(b);
                Charge(b, r, st);                            // paid once per stage per world, kept in the save, even if the stage was reached while no flight was loaded
                seen.TryGetValue(r.body, out int was);
                if (st == was) continue;
                seen[r.body] = st;
                if (!primed) continue;                       // first sight after a load: record, don't announce old damage
                if (st > was) Worse(b, was, st); else Better(b, st);
            }
            primed = true;
        }

        void Worse(CelestialBody b, int was, int now)
        {
            ScreenMessages.PostScreenMessage(string.Format(Reaction[now], b.bodyName), 9f, ScreenMessageStyle.UPPER_CENTER);
            Debug.Log($"[BDNukes]: {b.bodyName} is now {StageName[now]} (was {StageName[was]})");
        }

        static void Charge(CelestialBody b, NukeWorldRecord rec, int now)
        {
            if (!NukeSettings.Current.worldConsequences || HighLogic.CurrentGame == null || HighLogic.CurrentGame.Mode != Game.Modes.CAREER || Reputation.Instance == null) return;
            if (now <= rec.paidStage) return;
            float cost = 0f;
            for (int i = rec.paidStage + 1; i <= now && i < RepCost.Length; i++) cost += RepCost[i];
            rec.paidStage = now;
            if (cost <= 0f) return;
            Reputation.Instance.AddReputation(-cost, TransactionReasons.None);
            ScreenMessages.PostScreenMessage($"The Kerbals will not forget {b.bodyName}: -{cost:0} reputation.", 7f, ScreenMessageStyle.UPPER_CENTER);
        }

        void Better(CelestialBody b, int now)
        {
            if (now >= 4) return;
            ScreenMessages.PostScreenMessage($"Mission Control: {b.bodyName} is recovering ({StageName[now]}).", 6f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>Ash in the low sky of a damaged world, strongest at ground level and gone by ~6 km.</summary>
        static void AshSky(NukeSettings s)
        {
            if (!s.worldAshSky) return;
            var v = FlightGlobals.ActiveVessel;
            var b = v != null ? v.mainBody : null;
            if (b == null || !b.atmosphere) return;
            int st = NukeWorldDamage.Stage(b);
            if (st < 2) return;
            float alt = (float)v.altitude;
            float low = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(500f, 6000f, alt));
            if (low <= 0.01f) return;
            float k = st == 2 ? 0.10f : 0.20f;
            // the sunlit ash is grey-brown; the molten surface adds a dull red at the horizon, but the screen veil stays neutral
            NukeFXManager.AddDustVeil(k * low, new Color(0.30f, 0.26f, 0.23f));
        }
    }
}

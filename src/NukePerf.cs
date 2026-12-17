using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace BDNukes
{
    /// <summary>
    /// Cheap section timers for finding what a blast costs on the CPU. Off by default (Begin returns 0 and End does
    /// nothing, so a call costs one static bool read); the in-game test probe turns it on and reads Report().
    /// Nothing here allocates once a key has been seen.
    /// </summary>
    internal static class NukePerf
    {
        public static bool On;
        /// <summary>Test switch: skip the volumetric/low-res pass entirely, to measure what the GPU side of the cloud costs.</summary>
        public static bool SkipCompositor;
        /// <summary>Test switches: leave out the cloud's ground shadow, the fireball light pass, the refracting shock shell.</summary>
        public static bool NoShadow, NoFireLight, NoShock;

        class Acc { public double ms, worst; public int n; }
        static readonly Dictionary<string, Acc> acc = new Dictionary<string, Acc>();
        static readonly double toMs = 1000.0 / Stopwatch.Frequency;

        public static long Begin() => On ? Stopwatch.GetTimestamp() : 0L;

        public static void End(string key, long t0)
        {
            if (t0 == 0L) return;
            double ms = (Stopwatch.GetTimestamp() - t0) * toMs;
            Acc a;
            if (!acc.TryGetValue(key, out a)) { a = new Acc(); acc[key] = a; }
            a.ms += ms; a.n++;
            if (ms > a.worst) a.worst = ms;
        }

        public static void Reset() { acc.Clear(); }

        /// <summary>One line per section: calls, total ms, mean ms per call, worst ms.</summary>
        public static string Report()
        {
            var sb = new StringBuilder();
            var keys = new List<string>(acc.Keys);
            keys.Sort((x, y) => acc[y].ms.CompareTo(acc[x].ms));
            foreach (var k in keys)
            {
                var a = acc[k];
                sb.Append("    ").Append(k.PadRight(28)).Append(" n=").Append(a.n).Append(" total=").Append(a.ms.ToString("F1"))
                  .Append("ms mean=").Append((a.ms / System.Math.Max(1, a.n)).ToString("F3")).Append("ms worst=").Append(a.worst.ToString("F2")).Append("ms\n");
            }
            return sb.ToString();
        }
    }
}

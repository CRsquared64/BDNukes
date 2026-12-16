using System;
using static BDNukes.AftermathClimate;

static void Check(bool condition, string scenario)
{
    if (!condition) throw new Exception(scenario);
    Console.WriteLine("PASS " + scenario);
}

Check(!Winter(false, false, 0, 0, 50000), "airless world");
Check(!Winter(true, true, 0, 70000, 50000), "ocean spray only");
Check(!Winter(true, false, 0, 70000, 20), "small event does not trigger winter");
Check(!Winter(true, false, 30000, 70000, 50000), "high atmosphere");
Check(Winter(true, false, 0, 70000, 1000), "large surface event");
Check(Strength(-2, 10000) == 0, "delayed event");
Check(Strength(60, 10000) < Strength(600, 10000), "gradual onset");
Check(Strength(100000000, 50000) == Strength(100000, 50000) && Strength(100000, 50000) > .95f, "permanent winter after time warp");
Check(Strength(100000, 1000) < Strength(100000, 50000), "severity");
Check(Snow(true, true, 288), "Kerbin-like snowfall");
Check(!Snow(false, false, 210), "dry planet");
Check(!Snow(true, false, 420), "hot non-oxygenated ocean planet");

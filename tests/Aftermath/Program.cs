using System;
using static BDNukes.AftermathClimate;

static void Check(bool condition, string scenario)
{
    if (!condition) throw new Exception(scenario);
    Console.WriteLine("PASS " + scenario);
}

Check(!Winter(false, false, 0, 0, 50000), "airless world");
Check(!Winter(true, true, 0, 70000, 50000), "ocean spray only");
Check(!Winter(true, false, 30000, 70000, 50000), "high atmosphere");
Check(!Winter(true, false, 5000, 70000, 1000), "a 1 Mt airburst 5 km up lofts no soot");
Check(Winter(true, false, 0, 70000, 1000), "large surface event");
Check(Winter(true, false, 0, 70000, 10), "small surface burst still adds soot");
Check(Onset(-2) == 0, "delayed event");
Check(Onset(60) < Onset(600), "gradual onset");
Check(Onset(1800) > .999, "storm fully built after half an hour");
Check(Math.Abs(Soot(1000) - 1) < 1e-9 && Soot(100) < Soot(1000) && Soot(100000) > 20, "soot grows slower than yield");
Check(Math.Abs(SootToKt(Soot(37000)) - 37000) < 1, "soot round trips to kilotons");
Check(Severity(Soot(1)) == 0 && Severity(Soot(10)) == 0 && Severity(Soot(100)) == 0, "single 1, 10 and 100 kt bursts leave no winter");
Check(Severity(Soot(1000)) < .06, "one megaton is barely visible");
Check(Severity(Soot(5000)) > .15 && Severity(Soot(5000)) < .35, "five megatons is a light winter");
Check(Severity(Soot(50000)) > .75 && Severity(Soot(100000)) > .9, "fifty and a hundred megatons are a heavy winter");
Check(Severity(20 * Soot(100)) > .3, "twenty 100 kt bursts add up");
Check(Severity(100 * Soot(10)) > .3, "a hundred 10 kt bursts add up");
Check(Severity(10 * Soot(1000)) > Severity(Soot(5000)), "ten 1 Mt bursts outweigh one 5 Mt burst");
Check(Severity(1e9) == Severity(1e8) || Severity(1e9) > .999, "permanent winter after time warp saturates");
Check(Severity(Soot(1000)) < Severity(Soot(50000)), "severity rises with yield");

Check(Snow(true, true, 288), "Kerbin-like snowfall");
Check(!Snow(false, false, 210), "dry planet");
Check(!Snow(true, false, 420), "hot non-oxygenated ocean planet");

var timer = System.Diagnostics.Stopwatch.StartNew();
var slices = BDNukes.WinterDensity.Bake();
Check(slices.Length == 24, "cloud depth");
const int size = BDNukes.WinterDensity.Size;
double change = 0, contrast = 0, boundary = 0, opacity = 0, top = 0, bottom = 0;
int holes = 0;
for (int p = 0; p < size * size; ++p)
{
    double through = 1;
    int i = p * 4 + 3;
    for (int k = 0; k < slices.Length; ++k)
    {
        byte value = slices[k][i];
        through *= 1 - value / 255d * .32;
        if (k > 0)
        {
            change += Math.Abs(value - slices[k-1][i]);
            contrast += Math.Abs(value - slices[k-1][(i + size * 100) % (size * size * 4)]);
        }
        if (p % size == 0) boundary += Math.Abs(value - slices[k][i+(size-1)*4]);
    }
    top += slices[20][i-3];
    bottom += slices[3][i-3];
    opacity += 1 - through;
    if (through > .35) ++holes;
}
opacity /= size * size;
Console.WriteLine($"Baked in {timer.ElapsedMilliseconds} ms, mean opacity {opacity:F2}, thin sky {holes*100d/(size*size):F1}%");
Check(change < contrast * .65, "density is coherent between neighbouring slices");
Check(boundary / (size * slices.Length) < 15, "periodic field has no hard seam");
Check(top > bottom * 1.4, "upper deck lights the denser underside indirectly");
Check(opacity > .55 && opacity < .98 && holes > 100, "broken storm deck retains lighter gaps");

var profiles = BDNukes.WinterDensity.Profiles(slices);
int depth = slices.Length;
Check(profiles.Length == depth*2, "both vertical cuts available");
for (int k = 0; k < depth; ++k)
for (int j = 0; j < depth; ++j)
{
    int row = (int)((.5f+.41f*((k+.5f)*2/depth-1))*size);
    int a = 4*(j*size+size/2);
    if (profiles[k][a] != slices[j][4*(row*size+size/2)] ||
        profiles[k+depth][a] != slices[j][4*(size/2*size+row)])
        throw new Exception("vertical lighting mismatch");
    if (profiles[k][4*j*size+3] != 0 || profiles[k+depth][4*(j+1)*size-1] != 0)
        throw new Exception("hard edge on vertical cut");
}
Console.WriteLine("PASS profiles preserve light and feather the perimeter");

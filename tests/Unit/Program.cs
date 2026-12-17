// dotnet run --project tests/Unit
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using BDNukes;
using UnityEngine;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
var all = new NukeSettings();
ChangeFields(all);
all.Validate();
RoundTrip("all fields", all, requireChanged: true);

foreach (var preset in Enum.GetValues<NukePreset>())
{
    var settings = new NukeSettings();
    ChangeFields(settings);
    settings.ApplyPreset(preset);
    bool ok = preset switch
    {
        NukePreset.Cinematic => settings.cinematicCamera && settings.cinematicSlowMo && settings.paceFarShots && settings.screenTint > 1,
        NukePreset.Performance => settings.maxParticles <= 2500 && !settings.lightShadows && !settings.cloudShadows && settings.cloudLifetime <= 90,
        NukePreset.Realistic => !settings.cinematicSlowMo && settings.vacuumPhysics && settings.nukeImpulseScale == 1 && settings.worldDamage && settings.worldHealDays == 20,
        _ => false
    };
    if (!ok) throw new Exception("Unexpected settings for " + preset);
    RoundTrip(preset.ToString(), settings);
}

// Older files can specify cloud quality by hand, with no preset or recently added keys.
File.WriteAllText(NukeSettings.UserFile, "BDNUKES_SETTINGS\n{\nvolumetricSteps = 41\nblastAlert = false\n}\n");
NukeSettings.Reload();
var legacy = NukeSettings.Current;
if (legacy.volumetricQuality != NukeQuality.Custom || legacy.volumetricSteps != 41 || legacy.blastAlert ||
    !legacy.blastAlertSound || legacy.worldHealDays != new NukeSettings().worldHealDays)
    throw new Exception("Legacy overrides or missing-key defaults changed");
RoundTrip("legacy overrides", legacy);

// Stage M offsets its target into the ocean. At full depth factor the
// spray head starts at 1.5 * 1.3 R and the skirt reaches 1.3 * 1.3 R.
// Exercise the production scale across the full range, including the handoff.
float lastRadius = 0f;
for (int i = 0; i <= 90; i++)
{
    float kt = MathF.Pow(10f, i / 10f);
    float weight = NukeExtreme.Weight(kt);
    float physical = 70f * MathF.Pow(kt, .4f);
    float radius = NukeExtreme.Radius(physical, 600000f, weight);
    if (radius < lastRadius || radius > 28000f || (kt <= 1e6f && radius != physical))
        throw new Exception("Unexpected classic radius at " + kt);
    if (kt <= 1e5f && (weight != 0f || NukeExtreme.Shadow(weight, 0f) != 1f))
        throw new Exception("Ordinary burst affected at " + kt);
    // Worst shallow-water spray at the five-second close shot. Mirror the
    // water head, then include the classic box padding from NukeVolumeShader.Bounds.
    float tau = .9f + .12f * MathF.Sqrt(7.5f * radius);
    float head = 1.3f * radius * (2f - .5f * MathF.Exp(-5f / (1.2f * tau)));
    float halfWidth = (.32708f + .5852f + .45f) * 1.15f * head;
    if (kt >= 1e6f && (halfWidth >= 97200f || NukeExtreme.Shadow(weight, 30f) != 0f))
        throw new Exception("Planet-scale spray or flat shadow at " + kt);
    lastRadius = radius;
}
Console.WriteLine("PASS classic cloud scale and shadow through 1 Tt");

foreach (float kt in new[] { 1e6f, 1e9f })
{
    float weight = NukeExtreme.Weight(kt);
    float radius = NukeExtreme.Radius(70f * MathF.Pow(kt, .4f), 600000f, weight);
    float lastStem = 0f, lastBake = 1f;
    for (int i = 0; i <= 900; i++)
    {
        float age = i * .1f;
        float height = 3f + 4.5f * radius * (1f - MathF.Exp(-MathF.Max(0f, age - 4f) * 2.3f / 120f));
        float stem = NukeExtreme.Stem(weight, height, radius);
        float bake = NukeExtreme.GroundBake(weight, age, 4f);
        if (stem < lastStem || bake > lastBake || (height <= radius && stem != 0f) ||
            (height >= 1.5f * radius && stem != 1f) || (age >= 4f && bake != 0f) || (age <= 1.5f && bake != 1f))
            throw new Exception("Ground fireball handoff at " + kt + " kt, " + age + " s");
        lastStem = stem;
        lastBake = bake;
    }
}
if (NukeExtreme.Stem(0f, 3f, 100f) != 1f || NukeExtreme.GroundBake(0f, 5f, 4f) != 1f)
    throw new Exception("Ordinary ground fireball changed");
Console.WriteLine("PASS ground dome and rising stem at 1 Gt and 1 Tt");

// Reproduce the classic skylight probe across the underside of the cap.
// At 24/R extinction and cap scale 1.84 R it used to lose .60 of ambient.
float depth = .6f * 24f * 1.84f;
float transfer = NukeExtreme.DiffuseTransfer(1f, .9f, depth);
float contrast = .6f * (1f - MathF.Exp(-depth)) * (1f - transfer);
float midStem = .55f * (1f - transfer) + .6f * .6f * 1.65f * transfer;
if (contrast > .08f || midStem < .55f || midStem > 1.15f ||
    NukeExtreme.DiffuseTransfer(0f, .9f, depth) != 0f ||
    NukeExtreme.DiffuseTransfer(1f, 0f, depth) != 0f ||
    NukeExtreme.DiffuseTransfer(1f, .9f, 2f) != 0f)
    throw new Exception("Classic stem skylight discontinuity");
Console.WriteLine("PASS diffuse lighting across the opaque cap shadow");

// Stage M's wide view is barely above the tangent at ground zero.
// The raised shell must already have faded there. The high view can
// still resolve the cracks on the surface.
static float ScarDetail(float eastKm, float upKm)
{
    float radial = 600f + .626f + upKm;
    float distance = MathF.Sqrt(eastKm * eastKm + radial * radial);
    float above = radial - 602.4f;
    float range = MathF.Sqrt(eastKm * eastKm + above * above);
    return NukeExtreme.ShellDetail(NukeExtreme.ShellEdge(distance / 602.4f), radial / distance, range / 602.4f);
}
if (ScarDetail(216f, 35f) != 0f || ScarDetail(151.2f, 84.5f) < .7f ||
    ScarDetail(97.2f, 17.52f) != 0f || ScarDetail(194.4f, 35f) != 0f ||
    NukeExtreme.ShellDetail(.8f, -1f, 3f) != 0f || NukeExtreme.ShellDetail(.8f, 1f, .03f) != 0f ||
    NukeExtreme.ShellDetail(.8f, 1f, 1f) != 1f || NukeExtreme.ShellEdge(.99f) != 1f)
    throw new Exception("Magma shell visibility");
// Even the farthest corner of the last lit triangle must project onto
// Kerbin's disc. Check the ray's perpendicular distance to the centre.
for (int km = 3; km <= 1200; km++)
{
    double eye = 600d + km;
    double edge = NukeExtreme.ShellEdge((float)(eye / 602.4d));
    if (edge >= 1d) continue;
    double theta = Math.Acos(edge) + Math.Sqrt(2d) * Math.PI / NukeExtreme.ShellRows;
    double x = 602.4d * Math.Sin(theta), z = eye - 602.4d * Math.Cos(theta);
    if (eye * x / Math.Sqrt(x * x + z * z) > 600.001d)
        throw new Exception("Magma above the limb at altitude " + km);
}
float lastDetail = 0f;
for (int i = 0; i <= 50; i++)
{
    float detail = NukeExtreme.ShellDetail(.8f, .8f + i / 1000f, 1f);
    if (detail < lastDetail || detail - lastDetail > .06f) throw new Exception("Hard magma limb");
    lastDetail = detail;
}
if (NukeExtreme.LavaGlow(5f, 1f, 1f) != 0f || NukeExtreme.LavaGlow(90f, 90f, -1f) != 0f ||
    NukeExtreme.LavaGlow(90f, 90f, .16f) <= 0f || NukeExtreme.LavaGlow(150f, 150f, 1f) != 0f ||
    NukeExtreme.LavaGlow(5f, 5f, 1f) > .18f)
    throw new Exception("Unbounded lava glow");
Console.WriteLine("PASS magma detail at the limb and local afterglow");

// First time each envelope reaches its maximum on the normal-speed timeline.
static float Peak(Func<float, float> curve)
{
    float best = -1f, first = -1f;
    for (int i = 0; i <= 1200; i++)
    {
        float seconds = i / 10f;
        float value = curve(seconds);
        if (!float.IsFinite(value) || value < 0 || value > 1) throw new Exception("Invalid effect weight");
        if (value > best) { best = value; first = seconds; }
    }
    return first;
}

foreach (float kt in new[] { 1e6f, 1e7f, 1e8f, 1e9f })
{
    float k = NukeExtreme.Weight(kt);
    float exposure = Peak(t => NukeExtreme.Exposure(k, t));
    float front = Peak(t => NukeExtreme.Front(k, t));
    float dust = Peak(t => NukeExtreme.Dust(k, t));
    float aftermath = Peak(t => NukeExtreme.Aftermath(k, t));
    if (exposure != 0f || front != 2.5f || dust != 5f || aftermath != 60f ||
        NukeExtreme.Exposure(k, 1.6f) != 0f || NukeExtreme.Front(k, 10f) != 0f ||
        NukeExtreme.Dust(k, 1f) != 0f || NukeExtreme.Aftermath(k, 25f) != 0f)
        throw new Exception("Overlapping extreme effects at " + kt);
    float r = NukeExtreme.Radius(70f * MathF.Pow(kt, .4f), 600000f, k);
    if (NukeExtreme.ShockRadius(r, 420f, 0f, k) != 0f ||
        NukeExtreme.ShockRadius(r, 420f, 3f, k) != r + 1260f ||
        NukeExtreme.ShockRadius(r, 420f, 5f, k) >= 97200f)
        throw new Exception("Unexpected front arrival at " + kt);
    Console.WriteLine($"PASS {kt} kt peak seconds (exposure {exposure}, front {front}, dust {dust}, aftermath {aftermath})");
}
if (NukeExtreme.Exposure(0, 5) != 1 || NukeExtreme.Front(0, 60) != 1 || NukeExtreme.Dust(0, 0) != 1 ||
    NukeExtreme.Aftermath(0, 0) != 1 || NukeExtreme.ShockRadius(100, 420, 1, 0) != 520)
    throw new Exception("Ordinary timeline changed");

static void ChangeFields(object settings)
{
    foreach (var field in settings.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
    {
        object value = field.GetValue(settings);
        if (value is NukeQualityValues) { ChangeFields(value); continue; }
        field.SetValue(settings, value switch
        {
            bool b => !b,
            int i => i + 1,
            float when field.Name == "textureScale" => 2f,
            float when field.Name == "billowRotationSign" => -1f,
            float f => f == 0 ? 0.12345678f : f * 0.8123456f,
            string when field.Name == "beltBodies" => "Duna, Laythe",
            string => "bdnukes",
            KeyCode => KeyCode.F11,
            NukeQuality => NukeQuality.Custom,
            _ => throw new Exception("Add a test value for " + field.Name)
        });
    }
}

static Dictionary<string, object> Fields(object settings)
{
    var result = new Dictionary<string, object>();
    foreach (var field in settings.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
    {
        var value = field.GetValue(settings);
        if (value is NukeQualityValues)
            foreach (var pair in Fields(value)) result.Add(field.Name + "." + pair.Key, pair.Value);
        else result.Add(field.Name, value);
    }
    return result;
}

static void RoundTrip(string name, NukeSettings settings, bool requireChanged = false)
{
    var expected = Fields(settings);
    var defaults = Fields(new NukeSettings());
    if (!settings.Save()) throw new IOException("Save failed");
    NukeSettings.Reload();
    var actual = Fields(NukeSettings.Current);
    var failures = new List<string>();
    foreach (var (key, value) in expected)
    {
        if (requireChanged && Equals(value, defaults[key])) failures.Add(key + " still at default");
        if (!Equals(value, actual[key])) failures.Add($"{key} expected {value}, got {actual[key]}");
    }
    if (failures.Count > 0) throw new Exception(name + "\n" + string.Join("\n", failures));
    Console.WriteLine($"PASS {name} ({expected.Count} values)");
}

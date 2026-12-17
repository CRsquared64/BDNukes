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

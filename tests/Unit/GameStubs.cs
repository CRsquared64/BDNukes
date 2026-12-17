// The linked settings code uses the test assembly's bin directory for PluginData.
// Only the single-node, scalar ConfigNode operations used by settings are needed here.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace UnityEngine
{
    enum KeyCode { None, LeftAlt, RightAlt, F6, F8, F10, F11 }
    static class Input
    {
        public static bool GetKey(KeyCode key) => false;
        public static bool GetKeyDown(KeyCode key) => false;
    }
    static class Mathf
    {
        public static float Clamp(float v, float min, float max) => Math.Clamp(v, min, max);
        public static int Clamp(int v, int min, int max) => Math.Clamp(v, min, max);
        public static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);
        public static float Max(float a, float b) => Math.Max(a, b);
    }
    static class Debug
    {
        public static void Log(string message) { }
        public static void LogError(string message) => throw new Exception(message);
        public static void LogWarning(string message) => throw new Exception(message);
    }
}

class GameDatabase
{
    public static GameDatabase Instance => null;
    public ConfigNode[] GetConfigNodes(string name) => Array.Empty<ConfigNode>();
}

class ConfigNode
{
    readonly Dictionary<string, string> values = new();
    string name;
    public ConfigNode AddNode(string key) { name = key; return this; }
    public ConfigNode GetNode(string key) => key == name ? this : null;
    public void AddValue(string key, string value) => values.Add(key, value);
    public bool HasValue(string key) => values.ContainsKey(key);
    public string GetValue(string key) => values.GetValueOrDefault(key);
    public void TryGetValue<T>(string key, ref T value)
    {
        if (HasValue(key)) value = (T)Convert.ChangeType(values[key], typeof(T), CultureInfo.InvariantCulture);
    }
    public void TryGetEnum<T>(string key, ref T value, T fallback) where T : struct
    {
        if (HasValue(key)) value = Enum.TryParse<T>(values[key], out var parsed) ? parsed : fallback;
    }
    public void Save(string path, string comment)
    {
        using var file = File.CreateText(path);
        file.WriteLine(name);
        file.WriteLine("{");
        foreach (var pair in values) file.WriteLine($"    {pair.Key} = {pair.Value}");
        file.WriteLine("}");
    }
    public static ConfigNode Load(string path)
    {
        using var file = File.OpenText(path);
        var node = new ConfigNode().AddNode(file.ReadLine());
        if (file.ReadLine() != "{") throw new FormatException();
        string line;
        while ((line = file.ReadLine()) != "}")
        {
            var parts = line.Split('=', 2);
            node.AddValue(parts[0].Trim(), parts[1].Trim());
        }
        return node;
    }
}

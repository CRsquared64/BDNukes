// Recovers the baked fireball textures (Assets/Sim/*) from an existing shader bundle, so the shaders can be rebuilt
// without re-running the Blender bakes.
//   Unity -batchmode -quit -projectPath unity -executeMethod BDNukesExtract.Run   (env BDN_OLD_BUNDLE = path of the old bundle)
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class BDNukesExtract
{
    public static void Run()
    {
        string path = Environment.GetEnvironmentVariable("BDN_OLD_BUNDLE");
        var b = AssetBundle.LoadFromFile(path);
        if (b == null) throw new Exception("cannot load " + path);
        int n3 = 0, nt = 0;
        foreach (var name in b.GetAllAssetNames())
        {
            if (!name.StartsWith("assets/sim/")) { Debug.Log("[BDNukesExtract] other asset " + name); continue; }
            string real = "Assets/" + name.Substring("assets/".Length);
            string dir = Path.GetDirectoryName(real);
            Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Application.dataPath), dir));
            var o = b.LoadAsset(name);
            if (o is TextAsset ta)
            {
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.dataPath), real), ta.text); nt++;
            }
            else if (o is Texture3D t)
            {
                var px = t.GetPixels32();
                var c = new Texture3D(t.width, t.height, t.depth, TextureFormat.RGBA32, false) { wrapMode = t.wrapMode, filterMode = t.filterMode };
                c.SetPixels32(px); c.Apply(false, false);
                AssetDatabase.CreateAsset(c, real); n3++;
            }
            else Debug.Log("[BDNukesExtract] skipped " + name + " " + (o != null ? o.GetType().Name : "null"));
        }
        AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
        Debug.Log("[BDNukesExtract] done: " + n3 + " textures, " + nt + " meta files");
        b.Unload(false);
    }
}

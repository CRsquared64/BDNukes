using UnityEngine;

namespace BDNukes
{
    // Stored in the game scenario, never in the machine-wide graphics preset.
    internal sealed class AftermathOptions
    {
        public bool chosen, enabled, weather = true, snow = true, waves = true, scars = true, ejecta = true, asteroids;
        public void Load(ConfigNode n)
        {
            if (n == null) return;
            n.TryGetValue("chosen", ref chosen);
            n.TryGetValue("enabled", ref enabled);
            n.TryGetValue("weather", ref weather);
            n.TryGetValue("snow", ref snow);
            n.TryGetValue("waves", ref waves);
            n.TryGetValue("scars", ref scars);
            n.TryGetValue("ejecta", ref ejecta);
            n.TryGetValue("asteroids", ref asteroids);
        }

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode("AFTERMATH_OPTIONS");
            n.AddValue("chosen", chosen);
            n.AddValue("enabled", enabled);
            n.AddValue("weather", weather);
            n.AddValue("snow", snow);
            n.AddValue("waves", waves);
            n.AddValue("scars", scars);
            n.AddValue("ejecta", ejecta);
            n.AddValue("asteroids", asteroids);
        }

        public void Controls()
        {
            weather = GUILayout.Toggle(weather, " Winter, storms and drifting ash");
            snow = GUILayout.Toggle(snow, " Snowfall and ground cover during winter");
            waves = GUILayout.Toggle(waves, " Tsunamis and sea spray");
            scars = GUILayout.Toggle(scars, " Terrain craters • preserve major impacts");
            ejecta = GUILayout.Toggle(ejecta, " Orbital debris on airless worlds");
            asteroids = GUILayout.Toggle(asteroids, " Permanently destroy nearby uncrewed asteroids");
        }
    }

    internal sealed class AftermathWelcome : MonoBehaviour
    {
        const string Lock = "BDNukesAftermathWelcome";
        bool locked;
        void OnDisable() => Unlock();
        void Unlock()
        {
            if (locked) InputLockManager.RemoveControlLock(Lock);
            locked = false;
        }

        void OnGUI()
        {
            if (NukeAftermath.Options.chosen || HighLogic.CurrentGame == null ||
                (HighLogic.LoadedSceneIsFlight && !FlightGlobals.ready))
            {
                Unlock();
                return;
            }
            if (!locked) InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, Lock);
            locked = true;
            GUI.skin = HighLogic.Skin;
            float width = Mathf.Min(460, Screen.width - 16);
            GUI.depth = -100;
            var panel = new Rect((Screen.width-width)/2, Mathf.Max(4, Screen.height/2-208), width, 416);
            Color old = GUI.color;
            GUI.color = new Color(.045f, .064f, .085f, 1);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = old;
            GUILayout.BeginArea(new Rect(panel.x+16, panel.y+12, panel.width-32, panel.height-24));
            GUILayout.Label("BDNukes  /  Aftermath", HighLogic.Skin.box, GUILayout.ExpandWidth(true));
            Draw();
            GUILayout.EndArea();
        }

        void Draw()
        {
            var o = NukeAftermath.Options;
            GUILayout.Space(8);
            GUILayout.Label("Choose what lasts in this save. You can change these options from the BDNukes flight toolbar.");
            GUILayout.Space(6);
            o.Controls();
            GUILayout.Space(6);
            GUILayout.Label("Disabling Aftermath keeps the original crater and wave settings. Destroyed asteroids cannot be restored.");
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Keep original effects", GUILayout.Height(32))) { o.enabled = false; o.chosen = true; }
            if (GUILayout.Button("Enable Aftermath", GUILayout.Height(32))) { o.enabled = true; o.chosen = true; }
            GUILayout.EndHorizontal();
            if (o.chosen) Unlock();
        }
    }
}

using UnityEngine;

namespace BDNukes
{
    // One companion panel follows map focus and the current alert, including Previous and Dismiss.
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    internal sealed class NukeWorldHealthPanel : MonoBehaviour
    {
        const string LockId = "BDNukesWorldHealth";
        Rect rect;
        bool hidden, collapsed, locked;
        CelestialBody focus, alert;
        GUIStyle label;

        void Awake()
        {
            if (!HighLogic.LoadedSceneIsFlight && HighLogic.LoadedScene != GameScenes.TRACKSTATION &&
                HighLogic.LoadedScene != GameScenes.SPACECENTER) { enabled = false; return; }
            GameEvents.onHideUI.Add(Hide);
            GameEvents.onShowUI.Add(Show);
            rect = new Rect(Mathf.Max(8, Screen.width - 370), 110, 330, 1);
        }

        void SetLock(bool active)
        {
            if (active == locked) return;
            if (active) InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, LockId);
            else InputLockManager.RemoveControlLock(LockId);
            locked = active;
        }

        void Hide() { hidden = true; SetLock(false); }
        void Show() => hidden = false;
        void OnDestroy()
        {
            SetLock(false);
            GameEvents.onHideUI.Remove(Hide);
            GameEvents.onShowUI.Remove(Show);
        }

        void OnGUI()
        {
            if (hidden || FlightGlobals.Bodies == null || HighLogic.Skin == null) { SetLock(false); return; }
            bool map = HighLogic.LoadedScene == GameScenes.TRACKSTATION || (HighLogic.LoadedSceneIsFlight && MapView.MapIsEnabled);
            var target = map && PlanetariumCamera.fetch != null ? PlanetariumCamera.fetch.target : null;
            focus = target?.celestialBody ?? target?.vessel?.mainBody;
            var current = NukeAlert.Current;
            alert = current != null && NukeSettings.Current.blastAlert ? FlightGlobals.GetBodyByName(current.body) : null;
            if (focus == null && alert == null) { SetLock(false); return; }

            GUI.skin = HighLogic.Skin;
            if (label == null) label = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 13 };
            rect.height = 28f;
            rect = GUILayout.Window(GetInstanceID(), rect, Draw, "World health", GUILayout.Width(330f));
            rect.x = Mathf.Clamp(rect.x, 0f, Mathf.Max(0, Screen.width - rect.width));
            rect.y = Mathf.Clamp(rect.y, 0f, Mathf.Max(0, Screen.height - rect.height));
            SetLock(rect.Contains(Event.current.mousePosition));
        }

        void Draw(int id)
        {
            if (GUI.Button(new Rect(rect.width - 30, 2, 24, 19), collapsed ? "+" : "−")) collapsed = !collapsed;
            if (!collapsed)
            {
                if (alert != null) GUILayout.Label("Alert  ·  " + NukeWorldHealth.Readout(alert), label);
                if (focus != null && focus != alert) GUILayout.Label(NukeWorldHealth.Readout(focus), label);
            }
            GUI.DragWindow();
        }
    }
}

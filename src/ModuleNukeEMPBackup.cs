using System.Collections.Generic;

namespace BDNukes
{
    /// <summary>
    /// EMP backup circuit: while armed on any part of a vessel, a nuclear EMP pulse (see Patch_NukeFX_CalculateEMPEvent)
    /// leaves the whole vessel alone and it keeps working normally.
    /// </summary>
    public class ModuleNukeEMPBackup : PartModule
    {
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "EMP backup")]
        [UI_Toggle(affectSymCounterparts = UI_Scene.None, enabledText = "Armed", disabledText = "Off")]
        public bool armed = true;

        [KSPField(guiActive = true, guiName = "Pulses absorbed")]
        public int absorbed;

        /// <summary>True if any loaded part on the vessel carries an armed backup circuit.</summary>
        internal static bool Protects(Vessel v)
        {
            if (v == null) return false;
            foreach (var p in v.Parts)
                foreach (var m in p.Modules)
                    if (m is ModuleNukeEMPBackup b && b.armed) return true;
            return false;
        }

        /// <summary>Counts the pulse on every armed circuit of the vessel (shown in the part menu).</summary>
        internal static void Absorb(Vessel v)
        {
            foreach (var p in v.Parts)
                foreach (var m in p.Modules)
                    if (m is ModuleNukeEMPBackup b && b.armed) b.absorbed++;
        }

        public override string GetInfo() =>
            "While armed, a nuclear EMP pulse does nothing to this vessel: it keeps working normally.\nDoes not protect against blast, heat or radiation.";
    }
}

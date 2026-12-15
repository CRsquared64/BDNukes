namespace BDNukes
{
    internal interface IStrikeBodyFilter
    {
        bool CanTargetBody(CelestialBody body);
    }
    internal interface IStrikeWarheadCarrier
    {
        int ReleasedWarheads { get; }
        Vessel FollowWarhead(int index);
    }
    /// <summary>
    /// A weapon the strike planner window can list, check and launch: implemented by the part modules of BDNukes'
    /// strike vehicles (orbit-to-ground, interplanetary). BDArmory GPS ballistic missiles are wrapped separately by
    /// the planner. StrikeTarget is defined in NukeStrikeMath.cs.
    /// </summary>
    internal interface IStrikeWeapon
    {
        /// <summary>The part carrying the module (shown in the planner, used to find the vessel).</summary>
        Part StrikePart { get; }

        /// <summary>Short line for the planner list, e.g. "Orbital strike vehicle, 2 warheads".</summary>
        string StrikeDescription { get; }

        /// <summary>
        /// Can this weapon, from where its vessel is now, hit the target? `why` is a one-line reason shown in the
        /// window either way (delta-v margin, flight time, "target body not in this SOI", ...). `flightTime` is the
        /// estimated seconds from launch to impact (NaN if unknown).
        /// </summary>
        bool CanReach(StrikeTarget target, out string why, out double flightTime);

        /// <summary>Starts the attack. Returns the vessel to follow with the camera (or null), and a status line.</summary>
        Vessel Launch(StrikeTarget target, out string status);
    }

    /// <summary>
    /// A weapon that has to point before it can fire (the railgun): the planner keeps calling AimAt while its
    /// launch button is armed, and the module slews the craft until the barrel is on the target. Obstruction
    /// reports why the line is blocked so the window can flag the target instead of letting the user fire blind.
    /// </summary>
    internal interface IStrikeAimer
    {
        /// <summary>True once the barrel is within tolerance of the aim line.</summary>
        bool Aiming { get; }

        /// <summary>Why the beam cannot reach this target (null when the line is clear), e.g. "the planet is in the way".</summary>
        string Obstruction(StrikeTarget target);

        /// <summary>Starts (or redirects) the slew toward the target. Called every frame while the launch is armed.</summary>
        void AimAt(StrikeTarget target);

        /// <summary>Stops slewing (the shot fired, was cancelled, or the target changed).</summary>
        void StopAiming();
    }
}

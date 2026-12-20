namespace LocalToolkit;

internal enum PvpRadarTeam : byte { Unknown, Maelstrom, Adder, Flames }

// Packed ImGui colors (AABBGGRR). Immutable so saved preferences and picker previews can share a palette.
public sealed record PvpRadarColors
{
    public uint Flames { get; init; } = 0xFFD94E18;     // #184ED9
    public uint Maelstrom { get; init; } = 0xFF2521B8; // #B82125
    public uint Adder { get; init; } = 0xFF22EDFF;     // #FFED22
    public uint InRange { get; init; } = 0xFFFF55AE;
    public uint Threat { get; init; } = 0xFFB15BFF;
    public uint InnerClear { get; init; } = 0xFFFFFFFF;
    public uint InnerAlert { get; init; } = 0xFF2091FF;
    public uint OuterClear { get; init; } = 0xFFFFFFFF;
    public uint OuterAlert { get; init; } = 0xFF2091FF;
    public uint Enemy { get; init; } = 0xFF7773FF;
    public uint Ally { get; init; } = 0xFFF1DA68;

    // Frontline assignment includes freelancers. Battalion zero is also a generic friendly
    // value outside Frontline, so never infer a company in other PvP modes.
    internal static PvpRadarTeam TeamFor(bool frontline, byte battalion) => !frontline ? PvpRadarTeam.Unknown :
        battalion switch
        {
            0 => PvpRadarTeam.Maelstrom,
            1 => PvpRadarTeam.Adder,
            2 => PvpRadarTeam.Flames,
            _ => PvpRadarTeam.Unknown
        };

    internal (uint Color, bool Threat) Marker(in PvpAwareness.Contact c, int range)
    {
        if (c.Enemy && c.DistanceSquared <= range * range)
            return c.LockedOn || c.Attacking ? (Threat, true) : (InRange, false);
        return (c.Team switch
        {
            PvpRadarTeam.Flames => Flames,
            PvpRadarTeam.Maelstrom => Maelstrom,
            PvpRadarTeam.Adder => Adder,
            _ => c.Enemy ? Enemy : Ally
        }, false);
    }

    internal (uint Inner, uint Outer) Rings(PvpAwareness view, int range) =>
        (view.NearestEnemySquared <= range * range ? InnerAlert : InnerClear,
         view.NearestEnemySquared <= PvpAwareness.Radius * PvpAwareness.Radius ? OuterAlert : OuterClear);
}

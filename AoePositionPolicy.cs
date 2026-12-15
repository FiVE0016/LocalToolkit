namespace LocalToolkit;

// Only keep values across ticks. No references to client objects or another plugin's state.
internal readonly record struct AreaSample(long Time, ulong Player, uint Territory, uint Job,
    uint Action, ulong Target, int Minimum)
{
    internal bool Fresh(long now, ulong player, uint territory, uint job) =>
        Target is not (0 or 0xE0000000) && Action != 0 && Player == player && Territory == territory && Job == job &&
        Minimum is > 0 and < 50 && now - Time is >= 0 and <= 3000;

    internal int Threshold => Math.Max(Minimum, 2);
}

internal readonly record struct AreaShape(int CastType, float Radius, float HalfWidthOrDegrees)
{
    internal string Name => CastType switch { 2 => "自身圆形", 3 => "扇形", _ => "直线" };

    internal static AreaShape? Read(uint action, uint category, int type, int range, int effect, int width,
        bool self, bool hostile, bool ground)
    {
        // Only damaging GCDs observed in Wrath's DPS AoE branch. Don't chase an enemy-centred splash.
        if (category is not (2 or 3) || ground || effect is < 1 or > 30) return null;
        if (type == 2 && self && !hostile && range == 0 && effect <= 15)
            return new(2, effect, 0);
        if (!hostile || self || range <= 0 || range != effect) return null;
        if (type == 4 && width is > 0 and <= 20) return new(4, effect, width / 2f);
        if (type != 3) return null;
        // Action data has no cone angle. Use only families with known half-angles.
        return action switch
        {
            106 or 25783 => new(3, effect, 45), // BRD
            2870 or 16497 or 16499 or 25786 => new(3, effect, 60), // MCH
            7483 or 25781 or 7513 or 7530 or 37002 or 37003 => new(3, effect, 60), // SAM / RDM
            24384 => new(3, effect, 90), // RPR
            _ => null,
        };
    }
}

namespace LocalToolkit;

internal static class PvpRadarRange
{
    internal const int Min = 1, Max = 100;
    // Native PvP openers are 5, 15 or 25 m. Beyond these offsets every
    // supported job would already be at the same end of the radar scale.
    internal const int OffsetMin = Min - 25, OffsetMax = Max - 5;

    internal static int Unified(uint job, int basicRange, int offset)
    {
        var normal = Default(job, basicRange);
        if (!Jobs.Contains(job)) return normal;
        return Math.Clamp(normal + Math.Clamp(offset, OffsetMin, OffsetMax), Min, Max);
    }

    // Same order as the PvP job groups, including those without job-specific controls.
    internal static ReadOnlySpan<uint> Jobs =>
        [19, 21, 32, 37, 24, 28, 33, 40, 20, 22, 30, 34, 39, 41, 23, 31, 38, 25, 27, 35, 42];

    // A verified basic attack from the current client takes precedence. The fallback
    // also lets the settings page show the default before game data is available.
    internal static int Default(uint job, int basicRange = 0) =>
        basicRange is >= Min and <= Max ? basicRange : job switch
        {
            19 or 21 or 32 or 37 or 20 or 22 or 30 or 34 or 39 or 41 => 5,
            38 => 15,
            _ => 25,
        };
}

namespace LocalToolkit;

// Direction and CurrentAngle are separate wire enums, with opposite rear/flank numbers.
internal enum MeleeSide { Rear = 1, Flank = 2 }

internal readonly record struct MeleeHint(MeleeSide Side, uint Action, int Lead, uint Angle, bool Satisfied)
{
    internal static bool EnabledJob(uint job, int selected)
    {
        var bit = job switch { 20 => 1, 22 => 2, 30 => 4, 34 => 8, 39 => 16, 41 => 32, _ => 0 };
        return (selected & bit) != 0;
    }

    internal static bool TryRead(uint[]? data, ulong target, out MeleeHint hint)
    {
        hint = default;
        if (data is not [1 or 2, > 0, >= 1 and <= 3, > 0, > 0 and <= int.MaxValue, <= 2, <= 1] ||
            target is 0 or 0xE0000000 || data[3] != target) return false;
        var satisfied = data[0] == 1 ? data[5] == 2 : data[5] == 1;
        if (satisfied != (data[6] == 1)) return false;
        hint = new((MeleeSide)data[0], data[1], (int)data[2], data[5], satisfied);
        return true;
    }

    internal static float Cushion(int value) => value switch { 0 => 0, 2 => 1.5f, 3 => 3, _ => 0.5f };

    internal static bool CompatibleMovement(List<string>? modules, bool autoDutyPassive)
    {
        if (modules == null) return false;
        var movement = false;
        foreach (var name in modules)
        {
            // Wrath must remain the only job rotation. AutoDuty Passive includes an empty positional track.
            if (name == null || !name.StartsWith("BossMod.Autorotation.MiscAI.", StringComparison.Ordinal)) return false;
            if (name == "BossMod.Autorotation.MiscAI.GoToPositional" && !autoDutyPassive) return false;
            if (name == "BossMod.Autorotation.MiscAI.NormalMovement") movement = true;
        }
        return movement;
    }
}

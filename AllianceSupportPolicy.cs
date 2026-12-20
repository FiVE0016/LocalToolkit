namespace LocalToolkit;

// Order within a job is the fallback order for single-target heals. Utility actions
// are ranked independently so a full-health player can still have a lethal debuff.
internal static class AllianceSupportPolicy
{
    internal const uint Esuna = 7568, Swiftcast = 7561;
    internal const int Emergency = 50;
    internal static bool IsRaise(uint id) => id is 125 or 173 or 3603 or 24287;
    internal static bool IsHeal(uint id) => id is 120 or 135 or 137 or 140 or 3570 or 16531 or
        185 or 189 or 190 or 37015 or 3594 or 3595 or 3610 or 3614 or 24284 or 24291 or 24296;
    internal static bool IsSupport(uint id) => id == Esuna || IsHeal(id) || IsRaise(id);
    internal static bool IsEmergency(uint hp, uint max) => max > 0 && 100UL * hp <= Emergency * (ulong)max;

    internal static uint[] Spells(uint job, int level)
    {
        (uint Spell, int Level)[] heals = job switch
        {
            24 => [(140, 50), (3570, 60), (16531, 52), (137, 35), (135, 30), (120, 2), (125, 12)],
            28 => [(189, 45), (37015, 100), (185, 30), (190, 4), (173, 12)],
            33 => [(3614, 15), (3595, 34), (3610, 26), (3594, 2), (3603, 12)],
            40 => [(24296, 45), (24291, 30), (24284, 2), (24287, 12)],
            _ => [],
        };
        if (heals.Length == 0) return [];
        var result = heals.Where(e => e.Level <= level).Select(e => e.Spell).ToList();
        if (level >= 10) result.Add(Esuna);
        return result.ToArray();
    }

    // Do not spend the last lily, Aetherflow or Addersgall on another party.
    // Preserve the last charge of a direct emergency heal except for very low HP.
    internal static bool OfferHeal(uint id, int hp, int resource, bool regen, bool shield, bool moving) => id switch
    {
        140 => hp <= 15,
        3570 or 3614 => hp <= 30 || resource >= 2 && (hp <= 65 || moving),
        16531 or 189 or 24296 => resource >= 2 && (hp <= 65 || moving || resource >= 3),
        137 or 3595 => !regen && (hp > Emergency || moving),
        185 or 37015 => !shield && hp <= 75 && !moving,
        24291 => !shield,
        120 or 135 or 190 or 3594 or 3610 or 24284 => !moving,
        _ => false,
    };

    internal static bool IsShield(uint id) => id is 297 or 1918 or 2607 or 2608 or 2609;
    internal static bool IsRegen(uint id) => id is 158 or 835;
    internal static bool NoRaise(uint id) => id is 148 or 1140 or 418 or 1755 or 2449 or 3380 or 4263;
    internal static int CleansePriority(uint id, bool dispellable, int category, float seconds)
    {
        if (!dispellable || category != 2 || seconds is > 0 and < 0.7f) return 0;
        return id is 700 or 910 or 2965 or 3364 or 4558 or 4594 or 5184 or 5185 ? 2 : 1;
    }

    internal enum Task { None, LethalCleanse, UrgentHeal, Raise, Cleanse, Heal }
    internal static Task Choose(bool lethal, bool urgent, bool raise, bool cleanse, bool heal) =>
        lethal ? Task.LethalCleanse : heal && urgent ? Task.UrgentHeal : raise ? Task.Raise :
        cleanse ? Task.Cleanse : heal ? Task.Heal : Task.None;

    internal static int RaiseOrder(uint job) => job switch
    {
        24 or 28 or 33 or 40 => 0,
        19 or 21 or 32 or 37 => 1,
        27 or 35 => 2,
        _ => 3,
    };

    internal static bool CanPrepareSwiftcast(bool reserve, bool canRaise, bool active, int level) =>
        !reserve && canRaise && !active && level >= 18;

    internal static bool CanRaise(uint mp, double secondsDead, bool pending, bool anotherCaster,
        bool swift, bool swiftReady, bool requireSwift, bool moving) =>
        mp >= 6400 && secondsDead >= 2 && !pending && !anotherCaster &&
        (swift || swiftReady || !requireSwift && !moving);

    // The action-effect receiver only counts effects on the requested recipient.
    internal static bool Confirms(uint spell, byte effect, ushort value) => spell switch
    {
        Esuna => effect is 16 or 17,
        125 or 173 or 3603 or 24287 => effect == 14 && value is 148 or 1140,
        137 => effect == 14 && value == 158,
        3595 => effect == 4 || effect == 14 && value == 835,
        185 or 37015 or 24291 => effect == 4 || effect == 14 && IsShield(value),
        _ => IsHeal(spell) && effect == 4,
    };
}

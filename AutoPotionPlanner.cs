namespace LocalToolkit;

internal readonly record struct HealingPotion(uint ItemId, bool HighQuality, uint HealPercent, uint HealCap);

internal static class AutoPotionPlanner
{
    internal const uint MinimumUsefulPercent = 70;

    internal static uint EffectiveHeal(uint maxHp, HealingPotion potion) =>
        (uint)Math.Min((ulong)maxHp * potion.HealPercent / 100, potion.HealCap);

    internal static HealingPotion? Select(uint currentHp, uint maxHp, IEnumerable<HealingPotion> usablePotions)
    {
        if (currentHp == 0 || currentHp >= maxHp)
            return null;

        HealingPotion? best = null;
        (uint Remaining, uint Excess, bool HighQuality, uint Cap, uint Percent, uint Id) bestRank = default;
        var deficit = maxHp - currentHp;
        foreach (var potion in usablePotions)
        {
            var heal = EffectiveHeal(maxHp, potion);
            if (potion.ItemId == 0 || heal == 0 || (ulong)deficit * 100 < (ulong)heal * MinimumUsefulPercent)
                continue;
            var applied = Math.Min(deficit, heal);
            var rank = (deficit - applied, heal - applied, potion.HighQuality, potion.HealCap, potion.HealPercent, potion.ItemId);
            if (best.HasValue && rank.CompareTo(bestRank) >= 0)
                continue;
            best = potion;
            bestRank = rank;
        }

        return best;
    }
}

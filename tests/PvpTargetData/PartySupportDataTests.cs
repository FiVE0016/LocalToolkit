using System.Reflection;
using Lumina.Excel;
using GameAction = Lumina.Excel.Sheets.Action;
using GameStatus = Lumina.Excel.Sheets.Status;

internal static class PartySupportDataTests
{
    internal static void Run(Assembly kit, ExcelSheet<GameAction> actions, ExcelSheet<GameStatus> statuses,
        Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var type = kit.GetType("LocalToolkit.PartySupport", true)!;
        var buffs = type.GetMethod("Buffs", flags, [typeof(uint)])!.CreateDelegate<Func<uint, uint[]>>();
        var hasEffect = type.GetMethod("HasEffect", flags, [typeof(uint), typeof(uint)])!
            .CreateDelegate<Func<uint, uint, bool>>();

        var heal = type.GetMethod("SingleHeal", flags)!.CreateDelegate<Func<uint, uint, bool>>();
        var valid = type.GetMethod("ValidPartySkill", flags)!.CreateDelegate<Func<GameAction, bool>>();
        foreach (var (job, spell) in new (uint, uint)[] { (6,120), (24,135), (28,185), (28,37015), (33,3610), (40,24291) })
            check(heal(job, spell) && valid(actions.GetRow(spell)) && !heal(27, spell),
                $"healer job {job} supports single-target heal/shield {spell}");
        foreach (var (job, spell) in new (uint, uint)[] { (24,125), (24,7568), (24,131), (28,7437), (40,24285), (40,24295) })
            check(!heal(job, spell), $"preserve raise, cleanse, AoE, persistent link or movement target {spell}");

        // An explicit enemy must survive both layers of routing even with an ally locked.
        var instance = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        var route = type.GetMethod("Route", BindingFlags.NonPublic | BindingFlags.Instance)!
            .CreateDelegate<Func<GameAction, ulong, ulong, ulong>>(instance);
        foreach (var attack in new uint[] { 9, 119, 163, 3577 })
        {
            var row = actions.GetRow(attack);
            check(row.CanTargetHostile && route(row, 123, 456) == 123 && route(row, 456, 456) == ulong.MaxValue,
                $"hostile action {attack} follows the enemy and never the party lock");
        }
        check(route(actions.GetRow(125), 123, 456) == 123 && route(actions.GetRow(25801), 123, 456) == 123,
            "a revive target and a party-wide buff pass through unchanged");

        // A recipient's status can differ from the caster's, notably for WAR and DNC.
        (uint Job, uint Id, string Name, string Recipient, uint[] Effects)[] support =
        [
            (19, 7382, "干预", "干预", [1174, 2020]),
            (21, 16464, "原初的勇猛", "原初的武猛", [1858]),
            (23, 3561, "光阴神的礼赞凯歌", "光阴神的礼赞凯歌", [866]),
            (27, 25830, "苏生之炎", "苏生之炎", [2704, 2705]),
            (32, 7393, "至黑之夜", "至黑之夜", [1178]),
            (32, 25754, "献奉", "献奉", [2682]),
            (36, 18315, "仙人盾", "仙人盾", [2119]),
            (37, 25758, "刚玉之心", "刚玉之心", [2683]),
            (37, 16161, "石之心", "石之心", [1840]),
            (37, 16151, "极光", "极光", [1835]),
            (38, 16006, "闭式舞姿", "舞伴", [1824]),
        ];
        var offered = new HashSet<uint>();
        for (uint job = 0; job <= 42; job++)
        {
            var expected = support.Where(s => s.Job == job).Select(s => s.Id).ToHashSet();
            var actual = buffs(job);
            check(actual.Length == expected.Count && expected.SetEquals(actual), $"party buffs for job {job}");
            offered.UnionWith(actual);
        }

        foreach (var (job, id, name, recipient, effects) in support)
        {
            var action = actions.GetRow(id);
            // Rekindle is a transformed Summoner action without a direct ClassJob row.
            check(action.Name.ExtractText() == name && action.ClassJob.RowId == (id == 25830 ? 0u : job) &&
                !action.IsPvP && action.CanTargetParty && !action.CanTargetHostile && !action.AffectsPosition &&
                !action.TargetArea && action.DeadTargetBehaviour == 0 && action.EffectRange == 0 &&
                action.Range == (id == 18315 ? 25 : 30), $"CN single-target PvE support {id} {name}");
            foreach (var effect in effects)
            {
                var status = statuses.GetRow(effect);
                check(status.Name.ExtractText() == recipient && status.StatusCategory == 1 && hasEffect(id, effect),
                    $"CN recipient status {effect} for {id} {name}");
            }
            check(!hasEffect(id, 0) && !hasEffect(id, 2117) && !hasEffect(id, 2703),
                $"empty status, BLU Avail and Searing Light do not block {id}");
        }

        foreach (var id in new uint[] { 27, 7537, 7571, 11409, 18306, 18317, 24295, 29066 })
            check(!offered.Contains(id) && actions.GetRow(id).CanTargetParty,
                $"exclude cover, enmity transfer, rescue, sacrifice, raise, dashes and PvP action {id}");
    }
}

using System.Reflection;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using GameAction = Lumina.Excel.Sheets.Action;
using GameStatus = Lumina.Excel.Sheets.Status;

internal static class PartySupportDataTests
{
    internal static void Run(Assembly kit, ExcelSheet<GameAction> actions, ExcelSheet<GameStatus> statuses,
        ExcelSheet<ContentFinderCondition> duties, Action<bool, string> check)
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

        check(statuses.GetRow(167).Name.ExtractText() == "即刻咏唱" &&
            statuses.GetRow(1217).Name.ExtractText() == "无中生有", "reserve Swiftcast and Thin Air for the party");
        var invuln = kit.GetType("LocalToolkit.TankHitHistory", true)!.GetMethod("Invulnerability", flags)!
            .CreateDelegate<Func<uint, uint>>();
        foreach (var (job, buff, name) in new (uint, uint, string)[]
            { (19, 82, "神圣领域"), (21, 409, "死斗"), (32, 810, "行尸走肉"), (37, 1836, "超火流星") })
        {
            var skill = actions.GetRow(invuln(job));
            check(skill.Name.ExtractText() == name && !skill.IsPvP && skill.CanTargetSelf && !skill.TargetArea &&
                statuses.GetRow(buff).Name.ExtractText() == name, $"CN self-target invulnerability {job} {name}");
        }
        check(statuses.GetRow(811).Name.ExtractText() == "死而不僵" &&
            statuses.GetRow(3255).Name.ExtractText() == "出死入生", "CN separate Dark Knight recovery stages");
        var allianceSpell = type.GetMethod("AllianceSpell", flags, [typeof(uint), typeof(int)])!
            .CreateDelegate<Func<uint, int, uint>>();
        (uint Job, uint Id, string Name, int Level, int LastLevel)[] allianceHeals =
        [
            (24, 120, "治疗", 2, 29), (24, 135, "救疗", 30, 100),
            (28, 190, "医术", 4, 100),
            (33, 3594, "吉星", 2, 25), (33, 3610, "福星", 26, 100),
            (40, 24284, "诊断", 2, 100),
        ];
        foreach (var (job, id, name, level, lastLevel) in allianceHeals)
        {
            var skill = actions.GetRow(id);
            // Cure and Cure II belong to CNJ in the sheet even when cast by WHM.
            var category = skill.ClassJobCategory.Value;
            var available = job switch
            {
                24 => category.WHM, 28 => category.SCH, 33 => category.AST, 40 => category.SGE, _ => false,
            };
            check(available && skill.Name.ExtractText() == name && skill.ClassJobLevel == level &&
                valid(skill) && heal(job, id) && skill.CanTargetAlliance && skill.CanTargetAlly &&
                skill.ActionCategory.RowId == 2 && skill.EffectRange == 0 && skill.Range == 30,
                $"CN alliance single-target spell {id} {name} for job {job} at level {level}");
            check(allianceSpell(job, level) == id && allianceSpell(job, lastLevel) == id,
                $"alliance heal {id} for job {job} at synced levels {level}–{lastLevel}");
        }
        foreach (var (job, minimum) in new (uint, int)[] { (24, 2), (28, 4), (33, 2), (40, 2) })
            check(allianceSpell(job, 0) == 0 && allianceSpell(job, minimum - 1) == 0,
                $"no alliance heal below level {minimum} for job {job}");
        for (uint job = 0; job <= 42; job++)
            if (job is not (24 or 28 or 33 or 40))
                check(allianceSpell(job, 100) == 0, $"no alliance heal for unsupported job {job}");

        CheckAllianceSupport(kit, actions, statuses, check);
        var isAllianceRaid = type.GetMethod("IsAllianceRaid", flags, [typeof(ContentFinderCondition)])!
            .CreateDelegate<Func<ContentFinderCondition, bool>>();
        // The CN roulette flag independently identifies standard raids. Ocean fishing,
        // Delubrum Reginae and the chaotic raid also have three parties of eight.
        var raidCount = 0;
        foreach (var duty in duties)
        {
            check(isAllianceRaid(duty) == duty.AllianceRoulette,
                $"CN standard alliance raid classification for duty {duty.RowId}");
            if (!duty.AllianceRoulette) continue;
            var territory = duty.TerritoryType.Value;
            check(!duty.PvP && territory.ContentFinderCondition.RowId == duty.RowId,
                $"alliance raid territory {territory.RowId} resolves to duty {duty.RowId}");
            raidCount++;
        }
        check(raidCount >= 18, "CN alliance raids from Labyrinth of the Ancients through Windurst");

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

    private static void CheckAllianceSupport(Assembly kit, ExcelSheet<GameAction> actions,
        ExcelSheet<GameStatus> statuses, Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var policy = kit.GetType("LocalToolkit.AllianceSupportPolicy", true)!;
        var spells = policy.GetMethod("Spells", flags, [typeof(uint), typeof(int)])!
            .CreateDelegate<Func<uint, int, uint[]>>();
        var isRaise = policy.GetMethod("IsRaise", flags, [typeof(uint)])!.CreateDelegate<Func<uint, bool>>();

        // Use the CN job category, including CNJ/ACN actions and transformed spells without a direct job.
        // The level check excludes duty actions, while 30y excludes the fairy's 40y Embrace.
        var available = actions.Where(a => a.ClassJobLevel > 0 && !a.IsPvP && a.CanTargetAlliance &&
            a.Range == 30 && a.EffectRange == 0 && a.ClassJobCategory.IsValid &&
            a.ActionCategory.RowId is 2 or 4).ToArray();
        var all = new HashSet<uint>();
        for (uint job = 0; job <= 42; job++)
        {
            if (job is not (24 or 28 or 33 or 40))
            {
                check(spells(job, 100).Length == 0, $"alliance assistance excludes job {job}");
                continue;
            }
            var jobActions = available.Where(a => job switch
            {
                24 => a.ClassJobCategory.Value.WHM, 28 => a.ClassJobCategory.Value.SCH,
                33 => a.ClassJobCategory.Value.AST, 40 => a.ClassJobCategory.Value.SGE, _ => false,
            }).ToArray();
            for (var level = 0; level <= 100; ++level)
            {
                var expected = jobActions.Where(a => a.ClassJobLevel <= level).Select(a => a.RowId).ToHashSet();
                var offered = spells(job, level);
                check(offered.Length == expected.Count && expected.SetEquals(offered),
                    $"all CN alliance actions for job {job} at synced level {level}");
            }
            var ids = spells(job, 100);
            all.UnionWith(ids);
            check(ids.Count(isRaise) == 1 && ids.Contains(7568u), $"one raise and Esuna for healer {job}");
        }

        check(all.SetEquals([120, 125, 135, 137, 140, 173, 185, 189, 190, 3570, 3594, 3595, 3603, 3610,
            3614, 7568, 16531, 24284, 24287, 24291, 24296, 37015]), "CN four-healer alliance action catalogue");
        foreach (var id in all)
        {
            var a = actions.GetRow(id);
            var raise = id is 125 or 173 or 3603 or 24287;
            check(a.CanTargetParty && a.CanTargetAlly && !a.CanTargetHostile && !a.AffectsPosition &&
                !a.TargetArea && a.DeadTargetBehaviour == (raise ? 1 : 0) && isRaise(id) == raise,
                $"CN alliance recipient and life state for {id}");
            if (raise)
                check(!a.CanTargetSelf && a.ClassJobLevel == 12 && a.Cast100ms == 80 &&
                    a.PrimaryCostType == 3 && a.PrimaryCostValue == 24, $"CN raise cast and mana cost for {id}");
        }
        var esuna = actions.GetRow(7568);
        check(esuna.Name.ExtractText() == "康复" && esuna.ClassJobLevel == 10 && esuna.Cast100ms == 0 &&
            esuna.PrimaryCostType == 3 && esuna.PrimaryCostValue == 4, "CN Esuna level, cast and mana cost");
        foreach (var (id, cost) in new (uint, int)[] { (16531, 57), (189, 30), (24296, 68) })
            check(actions.GetRow(id).PrimaryCostType == cost && actions.GetRow(id).PrimaryCostValue == 1,
                $"one job resource for alliance heal {id}");

        foreach (var (id, name) in new (uint, string)[]
        {
            (148, "复活"), (1140, "复活"), (418, "生还"), (158, "再生"), (835, "吉星相位"),
            (297, "鼓舞"), (1918, "激励"), (2607, "均衡诊断"), (2608, "齐衡诊断"), (2609, "均衡预后"),
            (2606, "均衡"), (3884, "炽天附体"),
        })
            check(statuses.GetRow(id).Name.ExtractText() == name && statuses.GetRow(id).StatusCategory == 1,
                $"CN alliance action or recipient status {id} {name}");
        foreach (var id in new uint[] { 700, 910, 2965, 3364, 4558, 4594, 5184, 5185 })
        {
            var status = statuses.GetRow(id);
            check(status.StatusCategory == 2 && status.CanDispel && status.Description.ExtractText().Contains("无法战斗"),
                $"CN dispellable lethal debuff {id}");
        }
        foreach (var id in new uint[] { 210, 1769, 5473 })
            check(statuses.GetRow(id).Name.ExtractText() == "死亡宣告" && !statuses.GetRow(id).CanDispel,
                $"same-name Doom {id} is not removable with Esuna");
    }
}

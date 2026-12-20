using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using Skill = Lumina.Excel.Sheets.Action;
using Limits = LocalToolkit.WrathAllianceHealing.Limits;

namespace LocalToolkit;

internal sealed unsafe partial class PartySupport
{
    private long nextAllianceCheck, candidateSince, lastCandidateCheck;
    private ulong pendingAlly;
    // Wrath may retarget the base heal even when its adjusted action ID stays unchanged.
    // Protect only this exact request and its short native queue replay, never another recipient.
    [ThreadStatic] private static (uint Spell, ulong Target, long Until) allianceRequest;

    internal static bool KeepAllianceTarget(uint spell, ulong requested, ref ulong resolved)
    {
        var request = allianceRequest;
        if (spell == 0 || spell != request.Spell || requested != request.Target ||
            requested is 0 or DefaultTarget or ulong.MaxValue || Environment.TickCount64 > request.Until) return false;
        resolved = requested;
        return true;
    }
    internal AllianceHealReceipts AllianceReceipts { get; } = new();

    private static uint AllianceSpell(uint job, int level) => job switch
    {
        24 when level >= 30 => 135, 24 when level >= 2 => 120,
        28 when level >= 4 => 190,
        33 when level >= 26 => 3610, 33 when level >= 2 => 3594,
        40 when level >= 2 => 24284,
        _ => 0,
    };

    private static bool IsAllianceRaid(ContentFinderCondition duty) =>
        duty.ContentType.RowId == 5 && duty.ContentMemberType.IsValid &&
        duty.ContentMemberType.Value is { MembersPerParty: 8, PartyCount: 3 };

    private readonly Dictionary<string, int> allianceReasons = [];
    private long nextAllianceReport, nextCandidateScan;
    private int seenAlliance, eligibleAlliance;
    private string selectionReason = "";

    internal bool SkipAlliance(string reason)
    {
        allianceReasons[reason] = allianceReasons.GetValueOrDefault(reason) + 1;
        var now = Environment.TickCount64;
        if (nextAllianceReport == 0) nextAllianceReport = now + 5000;
        if (now >= nextAllianceReport)
        {
            nextAllianceReport = now + 15000;
            log.Information("[跨小队治疗] 外队阈值 {Threshold}%，最近扫描可见 {Seen}，达标 {Eligible}。检查次数 {Reasons}。",
                preferences.Current.AllianceHealingThreshold, seenAlliance, eligibleAlliance,
                string.Join("、", allianceReasons.Select(pair => $"{pair.Key} {pair.Value}")));
            allianceReasons.Clear();
            seenAlliance = eligibleAlliance = 0;
        }
        return false;
    }

    private bool HasSupportLock()
    {
        var locked = currentLock();
        return locked != 0 && !IsAllianceEnemyLock(locked);
    }

    internal bool CanCheckAlliance(bool canHeal)
    {
        if (submitting || !client.IsLoggedIn || client.IsPvP || !party.IsAlliance || !condition[ConditionFlag.InCombat] ||
            condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
            condition[ConditionFlag.Mounted] || condition[ConditionFlag.OccupiedInCutSceneEvent] ||
            condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.WatchingCutscene78] ||
            objects.LocalPlayer is not { IsDead: false, Address: not 0 } player ||
            AllianceSpell(player.ClassJob.RowId, player.Level) == 0)
            return false;
        if (canHeal) return SkipAlliance("本队治疗");
        if (condition[ConditionFlag.Casting] || player.IsCasting) return SkipAlliance("读条");
        if (Environment.TickCount64 < nextAllianceCheck) return SkipAlliance("提交间隔");
        if (condition[ConditionFlag.Jumping] || condition[ConditionFlag.Jumping61]) return SkipAlliance("跳跃");
        if (targets.SoftTarget != null || HasSupportLock()) return SkipAlliance("手选");
        if (paused()) return SkipAlliance("循环暂停");
        if (player.CurrentMp < 4000) return SkipAlliance("留蓝");
        return true;
    }

    // Wrath can queue DPS on the first eligible frame. A previous scan must never hide that frame.
    private static bool ShouldScan(long now, long nextScan, bool inWindow, int delay) =>
        inWindow || delay > 0 && now >= nextScan;

    internal bool TryAllianceHeal(WrathAllianceHealing rotation, Func<uint, bool, bool, bool> ready)
    {
        var now = Environment.TickCount64;
        if (!rotation.CanPrepare()) return SkipAlliance("等待公共冷却");
        var player = objects.LocalPlayer;
        if (player == null || data.GetExcelSheet<TerritoryType>().GetRowOrDefault(client.TerritoryType) is not { } zone ||
            !zone.ContentFinderCondition.IsValid || !IsAllianceRaid(zone.ContentFinderCondition.Value))
            return SkipAlliance("副本条件");
        if (rotation.Read(player.ClassJob.RowId, now, out var reason) is not { } limits) return SkipAlliance(reason);
        if (!ShouldScan(now, nextCandidateScan, rotation.InQueueWindow(limits.QueueWindow), limits.Delay))
            return SkipAlliance("等待公共冷却");
        nextCandidateScan = now + 80;
        if (ActionManager.MemberFunctionPointers.GetAdjustedActionId == null ||
            ActionManager.MemberFunctionPointers.GetActionStatus == null || ActionManager.MemberFunctionPointers.UseAction == null)
            return SkipAlliance("技能接口");

        var manager = ActionManager.Instance();
        if (manager == null || manager->ActionQueued || manager->AreaTargetingActionId != 0 ||
            manager->AnimationLock > 0)
        {
            SkipAlliance("已有动作");
            return manager != null && RaisePolicy.Preference(preferences.Current) != false &&
                now < swiftReservation && !manager->ActionQueued;
        }
        return PlanAllianceSupport(player, rotation, ready, limits, manager, now);
    }

    private bool SubmitAlliance(IPlayerCharacter player, IPlayerCharacter ally, uint spell, ActionManager* manager, long now)
    {
        if (manager->ActionQueued || HasSupportLock() || targets.SoftTarget != null ||
            !preferences.Current.AllianceHealing || !InReach(spell, player, ally) ||
            !IsCorrectRecipient(spell, ally) || manager->GetAdjustedActionId(spell) != spell)
            return SkipAlliance("提交前变化");

        submitting = true;
        try
        {
            nextAllianceCheck = now + 400;
            var previous = manager->LastUsedActionSequence;
            var caster = player.EntityId;
            var target = ally.EntityId;
            var chosen = ally.GameObjectId;
            allianceRequest = (spell, chosen, long.MaxValue);
            var queued = false;
            try
            {
                if (!manager->UseAction(ActionType.Action, spell, chosen)) return SkipAlliance("请求未受理");
                queued = manager->ActionQueued && manager->QueuedActionId == spell && manager->QueuedTargetId.Id == chosen;
            }
            finally { allianceRequest = queued ? (spell, chosen, now + 650) : default; }
            var sequence = manager->LastUsedActionSequence;
            AllianceReceipts.Submit(now, caster, spell, target, sequence == previous || manager->ActionQueued ? 0u : sequence);
            pendingAlly = 0;
            if (AllianceSupportPolicy.IsRaise(spell))
            {
                lastRaise = now;
                raisedTarget = target;
                swiftReservation = 0;
            }
            nextAllianceCheck = now + (spell is 140 or 3570 or 189 or 3614 or 24296 ? 600 : 1500);
            log.Information("[跨小队治疗] 已提交技能 {Action}，目标剩余体力 {HP}%。", spell,
                100UL * ally.CurrentHp / Math.Max(1u, ally.MaxHp));
            return true;
        }
        finally { submitting = false; }
    }

    private bool DelayElapsed(ulong id, long now, int seconds)
    {
        if (id != pendingAlly || now - lastCandidateCheck > 1000) candidateSince = now;
        pendingAlly = id;
        lastCandidateCheck = now;
        return id != 0 && now - candidateSince >= seconds * 1000L;
    }

    private static bool AtOrBelow(uint hp, uint max, int threshold) =>
        (ulong)hp * 100 <= (ulong)max * (uint)threshold;

    private bool OwnPartySafe(IPlayerCharacter player, Limits limits, Span<uint> own)
    {
        own.Clear();
        var injured = 0;
        var count = party.Length;
        if (count is < 1 or > 8) return false;
        for (var i = 0; i < count; i++)
        {
            var entry = party[i];
            if (entry == null || entry.EntityId is 0 or 0xE0000000) return false;
            var member = FindPlayer(entry);
            var hp = member?.CurrentHp ?? entry.CurrentHP;
            var max = member?.MaxHp ?? entry.MaxHP;
            if (member?.IsDead == true || hp == 0 || max == 0 || hp > max ||
                AtOrBelow(hp, max, limits.Single)) return false;
            if (member != null && CleanseNeed(member).Priority != 0) return false;
            own[i] = entry.EntityId;
            if (AtOrBelow(hp, max, limits.Area) && ++injured >= limits.Count) return false;
        }
        return own.Contains(player.EntityId);
    }

    private IPlayerCharacter? FindPlayer(Dalamud.Game.ClientState.Party.IPartyMember entry)
    {
        if (entry.GameObject is IPlayerCharacter member && member.EntityId == entry.EntityId) return member;
        return objects.SearchByEntityId(entry.EntityId) is IPlayerCharacter fallback && fallback.EntityId == entry.EntityId
            ? fallback : null;
    }

    private bool Eligible(IPlayerCharacter player, IPlayerCharacter ally, int threshold)
    {
        var injured = ally is { Address: not 0, IsDead: false, IsTargetable: true, CurrentHp: > 0 } &&
            (ally.StatusFlags & (StatusFlags.Hostile | StatusFlags.PartyMember)) == 0 &&
            ally.CurrentHp < ally.MaxHp;
        var follow = AllianceReceipts.ContinueHealing(Environment.TickCount64, player.EntityId, ally.EntityId, injured);
        return injured && (AtOrBelow(ally.CurrentHp, ally.MaxHp, threshold) ||
            follow && preferences.Current.AllianceHealToFull);
    }

    private IPlayerCharacter? SelectAllianceTarget(IPlayerCharacter player, Limits limits, int threshold,
        Func<IPlayerCharacter, bool> canCast, Action<IPlayerCharacter>? inspect)
    {
        Span<uint> own = stackalloc uint[8];
        selectionReason = "";
        if (!OwnPartySafe(player, limits, own))
        {
            selectionReason = "本队血量或名单";
            return null;
        }
        seenAlliance = eligibleAlliance = 0;
        IPlayerCharacter? best = null;
        // Dalamud's alliance list is separate from the player's party, and can contain empty slots.
        for (var i = 0; i < 20; i++)
        {
            var address = party.GetAllianceMemberAddress(i);
            if (address == 0 || party.CreateAllianceMemberReference(address) is not { } entry ||
                entry.EntityId is 0 or 0xE0000000 || own.Contains(entry.EntityId) ||
                FindPlayer(entry) is not { } ally) continue;
            if (ally.Address == 0 || !ally.IsTargetable ||
                (ally.StatusFlags & (StatusFlags.Hostile | StatusFlags.PartyMember)) != 0) continue;
            seenAlliance++;
            inspect?.Invoke(ally);
            if (!Eligible(player, ally, threshold)) continue;
            eligibleAlliance++;
            if ((best != null && (ulong)ally.CurrentHp * best.MaxHp >= (ulong)best.CurrentHp * ally.MaxHp) ||
                !canCast(ally))
                continue;
            best = ally;
        }
        return best;
    }
}

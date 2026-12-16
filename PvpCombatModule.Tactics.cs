using Dalamud.Game.ClientState.Objects.SubKinds;
using Skill = Lumina.Excel.Sheets.Action;
using static LocalToolkit.PvpTargetPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly PvpFocusTracker focus = new();
    private readonly PvpBurstTracker burst = new();
    private readonly record struct Hit(long At, uint Source, uint Target, uint Action);
    private readonly Queue<Hit> hits = new(64);
    private volatile bool watchingFocus;
    private bool observedFocus;
    private uint focusZone;
    private long nextFocusWarning;
    private int focusedCasts, earlyGuards;
    internal bool WatchingFocus => watchingFocus;

    // This callback may run outside the framework thread. Bound the queue even
    // on large maps and keep game data and object lookups on the framework.
    internal void QueueFocusHit(uint source, uint target, uint action)
    {
        if (source == target || source == 0 || target is 0 or 0xE0000000) return;
        lock (hits)
        {
            if (!watchingFocus) return;
            if (hits.Count >= 64) hits.Dequeue();
            hits.Enqueue(new(Environment.TickCount64, source, target, action));
        }
    }

    private void StopFocus()
    {
        if (!watchingFocus && focusZone == 0) return;
        watchingFocus = false;
        lock (hits) hits.Clear();
        focus.Reset();
        focusZone = 0;
        observedFocus = false;
    }

    private static bool FocusAction(Skill skill) =>
        skill.IsPvP && skill.CanTargetHostile && !skill.CanTargetSelf && !skill.TargetArea &&
        skill.CastType == 1 && skill.EffectRange == 0;

    private void RefreshFocus(long now)
    {
        try
        {
            var config = Preferences.Current;
            if (!config.PvpFocusFire || !(RotationEnabled || config.PvpTargeting) || !client.IsPvP ||
                client.TerritoryType == Den || !InPvp() || !daily.Ready || daily.Maintenance ||
                objects.LocalPlayer is not { IsDead: false, CurrentHp: > 0 } player || party.Length < 2)
            {
                StopFocus();
                return;
            }
            if (focusZone != client.TerritoryType) StopFocus();
            focusZone = client.TerritoryType;
            Span<uint> members = stackalloc uint[8];
            var n = 0;
            var length = Math.Min(party.Length, 8);
            for (var i = 0; i < length; i++)
                if (party[i] is { CurrentHP: > 0 } ally) members[n++] = ally.EntityId;
            focus.SetParty(player.EntityId, members[..n]);
            watchingFocus = true;
            Span<Hit> pending = stackalloc Hit[64];
            var count = 0;
            lock (hits)
                while (hits.TryDequeue(out var hit)) pending[count++] = hit;
            if (count == 0) return;
            var actions = data.GetExcelSheet<Skill>();
            foreach (var hit in pending[..count])
            {
                if (now - hit.At > PvpFocusTracker.WindowMs || !focus.IsTeammate(hit.Source) ||
                    actions.GetRowOrDefault(hit.Action) is not { } action || !FocusAction(action) ||
                    objects.SearchById(hit.Target) is not IPlayerCharacter) continue;
                if (focus.Record(hit.At, hit.Source, hit.Target) && !observedFocus)
                {
                    observedFocus = true;
                    log.Information("[PvP] 集火判断已收到小队成员的有效单体伤害。");
                }
            }
        }
        catch (Exception ex)
        {
            StopFocus();
            if (now < nextFocusWarning) return;
            nextFocusWarning = now + 15000;
            log.Warning("[PvP] 暂时无法读取集火信息，保留原选敌规则。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    private int FocusVotes(uint target, long now)
    {
        if (!Preferences.Current.PvpFocusFire) return 0;
        var classic = WatchingFocus && client.TerritoryType == focusZone ? focus.Count(now, target) : 0;
        return Preferences.Current.PvpSmartFocus && AllSkills
            ? PvpTacticalPolicy.Votes(classic, Awareness.Focus(target)) : classic;
    }

    private void ObserveFocusedCast(Plan plan, long now)
    {
        if (!Preferences.Current.PvpFocusFire || plan.Target != plan.Enemy || plan.Enemy > uint.MaxValue) return;
        var allies = FocusVotes((uint)plan.Enemy, now);
        if (allies > 0 && ++focusedCasts == 1)
            log.Information("[PvP] 首次向队友近期命中的敌人提交攻击，队友人数 {Count}。", allies);
    }
}

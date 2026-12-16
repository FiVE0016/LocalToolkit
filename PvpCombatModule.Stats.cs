using System.Text;
using Dalamud.Game.DutyState;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Smn = LocalToolkit.PvpSummonerPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly IDutyState duties;
    private readonly PvpRejectObserver rejectObserver;
    private readonly Queue<(PvpMatchStats.Reply Reply, uint Pet)> replies = new(64);
    private PvpMatchStats stats = new();
    private PvpMatchDiagnostics diagnostics = new();
    private volatile uint statsOwner;
    private uint statsZone;
    private bool statsDirty, completed;
    private long lastReportUpdate;
    private string currentStats = "", previousStats = "";
    internal string MatchReport => currentStats.Length > 0 ? currentStats :
        previousStats.Length > 0 ? previousStats : "还没有对战记录。狼狱练习不计入比赛。";

    private void QueueReply(PvpMatchStats.Reply reply, uint pet = 0)
    {
        lock (replies)
        {
            if (statsOwner == 0 || replies.Count >= 128) return;
            replies.Enqueue((reply, pet));
        }
    }

    // The existing receiver may run outside the framework. Copy numeric values
    // only; verify ownership of pet effects back on the framework thread.
    internal void ObserveResult(uint source, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects,
        FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId* targetEntityIds)
    {
        QueueTacticalEffect(source, header, effects, targetEntityIds);
        var owner = statsOwner;
        if (owner == 0 || header == null || header->ActionType != 1) return;
        if (source != owner && header->ActionId != 29413 &&
            (header->SourceSequence != 0 || PvpMatchStats.SummonFor(header->ActionId) == 0)) return;
        var hits = 0;
        long damage = 0;
        var scream = header->ActionId == PvpWarriorPolicy.Scream && header->SourceSequence == 0;
        PvpMatchStats.ScreamEffects control = default;
        if (effects != null)
            for (int i = 0; i < Math.Min(32, (int)header->NumTargets); ++i)
            {
                var before = damage;
                foreach (var e in effects[i].Effects)
                {
                    if (scream) control.Observe(i, e.Type, e.Value, e.Param4);
                    if (e.Type is 3 or 5 or 6 && (e.Param4 & 0x80) == 0)
                        damage += e.Value + ((e.Param4 & 0x40) != 0 ? e.Param3 << 16 : 0);
                }
                if (damage > before) ++hits;
            }
        if (source != owner && damage == 0) return;
        QueueReply(new(Environment.TickCount64, header->ActionId, header->SourceSequence,
            Hits: hits, Damage: damage, ScreamTargets: control.Count), source == owner ? 0 : source);
    }

    private void DrainReplies()
    {
        while (true)
        {
            (PvpMatchStats.Reply reply, uint pet) entry;
            lock (replies)
                if (!replies.TryDequeue(out entry)) break;
            var (reply, pet) = entry;
            if (pet != 0)
            {
                if (objects.SearchById(pet)?.OwnerId != statsOwner) continue;
                reply = reply.Action == 29413 ? reply with { OwnedTurret = true } : reply with { OwnedPet = true };
            }
            if (pet == 0 && reply.Sequence != 0) warriorTiming.ObserveReply(reply.Sequence, reply.At);
            if (!stats.Receive(reply)) continue;
            if (reply.Error == 579 && nextSupplement.TryGetValue(reply.Action, out var normal))
                nextSupplement[reply.Action] = stats.SupplementReadyAt(reply.Action, normal);
            warriorTiming.Receive(reply);
            if (reply.Action == PvpPaladinPolicy.Confiteor && reply.Error == 0 && reply.Sequence != 0)
                lastConfiteorConfirmed = reply.At;
            statsDirty = true;
            if (reply.Error != 0)
                log.Information("[PvP] 自动技能 {Action} 被游戏拒绝，返回值 {Code}。", reply.Action, reply.Error);
        }
    }

    private bool RecordAttempt(ActionManager* manager, uint action, long now, ushort previous, bool sent)
    {
        var seq = manager->LastUsedActionSequence;
        if (sent && statsOwner != 0 && seq != previous && (AllSkills || CurrentJob == PvpWarriorPolicy.Job))
            warriorTiming.Submit(now, action, seq);
        stats.Submit(now, action, previous == seq ? 0u : seq, sent);
        statsDirty = true;
        return sent;
    }

    private void RefreshMatch(long now)
    {
        if (statsOwner != 0)
        {
            DrainReplies();
            if (!client.IsLoggedIn || client.TerritoryType != statsZone || !client.IsPvP)
                FinishMatch();
            else if (now - lastReportUpdate >= (statsDirty ? 500 : 1000))
            {
                currentStats = ReportText(false);
                statsDirty = false;
                lastReportUpdate = now;
            }
        }
        if (completed || !client.IsLoggedIn || !client.IsPvPExcludingDen || client.TerritoryType is 0 or PvpTargetPolicy.Den ||
            (!RotationEnabled && statsOwner == 0)) return;
        if (statsOwner == 0 && objects.LocalPlayer is { EntityId: > 0 and not 0xE0000000 } player)
        {
            statsZone = client.TerritoryType;
            statsOwner = player.EntityId;
        }
        if (statsOwner == 0 || !daily.Ready || daily.Maintenance) return;
        var gauge = LimitBreakController.Addresses.Instance.Value != 0 ? LimitBreakController.Instance() : null;
        diagnostics.SampleGauge(now, gauge == null ? 0 : gauge->CurrentUnits, gauge == null ? 0 : gauge->BarUnits,
            condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted]);
        try { rejectObserver.Refresh(now); }
        catch (Exception e) { log.Debug("[PvP] 拒绝统计暂不可用。{Error}", DiagnosticPrivacy.Error(e)); }
    }

    private string ReportText(bool finished)
    {
        if (stats.Rows.Count == 0 && diagnostics.Capacity == 0 && !diagnostics.HasChecks) return "";
        var text = new StringBuilder(finished ? "上一场" : "本场");
        var rows = stats.Rows.Values;
        text.Append($"自动操作　尝试 {rows.Sum(x => x.Attempts)}　确认 {rows.Sum(x => x.Confirmed)}")
            .Append($"　拒绝 {rows.Sum(x => x.LocalRejects + x.ServerRejects)}　未确认 {rows.Sum(x => x.Unknown)}")
            .Append($"　命中 {rows.Sum(x => x.Hits)}　伤害 {rows.Sum(x => x.Damage):N0}");
        var gaugeText = diagnostics.GaugeText + stats.ScreamText;
        text.AppendLine().Append(gaugeText);
        text.AppendLine().Append(diagnostics.ElixirText());
        var rotation = diagnostics.RotationText();
        if (stats.Execution.Attempts > 0) rotation += "  " + stats.ExecutionText;
        text.AppendLine().Append(rotation);
        text.AppendLine().Append("技能　尝试 / 确认 / 本地拒绝 / 游戏拒绝 / 未确认 / 命中人次 / 伤害");
        var sheet = data.GetExcelSheet<Lumina.Excel.Sheets.Action>();
        var table = new List<MatchLine>();
        IEnumerable<uint> skills = stats.Rows.Keys;
        if (skills.Any(PvpMachinistPolicy.PlayerSkill))
            skills = skills.Union([PvpMachinistPolicy.Scatter, PvpMachinistPolicy.Turret, PvpMachinistPolicy.Spite]);
        if (stats.Rows.Keys.Any(id => sheet.GetRowOrDefault(id) is { IsPvP: true, ClassJob.RowId: Smn.Job }))
            skills = skills.Union([Smn.Bahamut, Smn.Phoenix]);
        foreach (var id in skills.Order())
        {
            var r = stats.Rows.GetValueOrDefault(id) ?? new PvpMatchStats.Row();
            var name = sheet.GetRowOrDefault(id)?.Name.ExtractText();
            table.Add(new(name ?? id.ToString(), r.Attempts, r.Confirmed, r.LocalRejects,
                r.ServerRejects, r.Unknown, r.Hits, r.Damage));
            text.AppendLine().Append($"{name ?? id.ToString()}　{r.Attempts} / {r.Confirmed} / {r.LocalRejects} / {r.ServerRejects} / {r.Unknown} / {r.Hits} / {r.Damage:N0}");
        }
        if (!rejectObserver.Bound) text.AppendLine().Append("未接入游戏拒绝事件，缺少回执的请求列为未确认。");
        var view = new MatchView(finished, table.OrderByDescending(r => r.Damage).ToArray(),
            gaugeText, diagnostics.ElixirText(), rotation, rejectObserver.Bound);
        if (finished) previousView = view;
        else currentView = view;
        return text.ToString();
    }

    private void FinishMatch()
    {
        try
        {
            if (statsOwner != 0)
            {
                DrainReplies();
                if (stats.Rows.Count != 0 || diagnostics.Peak > 0 || diagnostics.HasChecks)
                {
                    previousStats = ReportText(true);
                    log.Information("[PvP] {Stats}", previousStats.ReplaceLineEndings(" | "));
                }
            }
        }
        catch (Exception ex) { log.Debug("[PvP] 结算统计中断。{Error}", DiagnosticPrivacy.Error(ex)); }
        finally
        {
            statsOwner = statsZone = 0;
            lock (replies) replies.Clear();
            stats = new();
            diagnostics = new();
            statsDirty = false;
            currentStats = "";
            currentView = null;
            try { rejectObserver.Dispose(); }
            catch (Exception ex) { log.Debug("[PvP] 拒绝观察已停止。{Error}", DiagnosticPrivacy.Error(ex)); }
        }
    }

    private void OnZone(uint _)
    {
        ResetAwareness();
        wrathMode.ZoneChanged();
        icon.Clear();
        iconReady = false;
        nextIconProbe = 0;
        FinishMatch();
        completed = false;
        restWindow.Reset();
        cometWindow.Reset();
        summonerStand.Reset();
        nextSummonerCheck = 0;
        sprintWindow.Reset();
        ResetMachinist();
        nextSupplement.Clear();
        ResetFullRotation();
        lastConfiteorRequest = lastConfiteorConfirmed = 0;
        ResetWarrior();
        nextScream = nextSpite = nextTurret = holdUntil = nextTick = 0;
    }

    private void OnCompleted(IDutyStateEventArgs _)
    {
        if (!client.IsPvPExcludingDen && statsOwner == 0) return;
        completed = true;
        ResetAwareness();
        FinishMatch();
    }

    private void ResetMachinist()
    {
        ResetFinisher();
        ResetTurret();
    }
}

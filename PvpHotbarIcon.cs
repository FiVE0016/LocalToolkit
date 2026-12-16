using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using static FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule;
using Prepare = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.Delegates.PrepareSlotForRender;

namespace LocalToolkit;

internal sealed unsafe class PvpHotbarIcon : IDisposable
{
    // API 15 has 10 normal and 8 cross hotbars, with 16 live slots each.
    private readonly PvpIconFilter filter = new(18 * 16);
    private Hook<Prepare>? render;
    private IPluginLog? logger;
    private bool tracking, sealRock, renderUnavailable;
    private uint job, fixedIcon;
    private long sampleAt, reportAt;
    private int samples, mismatches, rendered, rawChanges, pauses, lastReported;
    private uint raw, uiIcon, uiAction;
    private static readonly string[] NormalBars = ["_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03",
        "_ActionBar04", "_ActionBar05", "_ActionBar06", "_ActionBar07", "_ActionBar08", "_ActionBar09"];
    private int lastBar = -1, otherRawChanges;
    private uint previousRaw;
    private Dictionary<uint, uint>? wrathButtons;
    private uint cachedAction, apparentAction, outputAction;
    private int splitImage, splitCache, splitApparent, splitOutput;
    private long lastSeen, checkRenderAt;
    internal bool Rendering { get; private set; }
    internal int Changes => filter.Changes;
    internal int Suppressed => filter.Suppressed;
    internal bool Found { get; private set; }

    private void StopRender()
    {
        // Turn the callback into a pure pass-through before disabling it.
        Rendering = false;
        try { if (render?.IsEnabled == true) render.Disable(); }
        catch (Exception ex)
        {
            renderUnavailable = true;
            logger?.Warning("[PvP] 单体键显示过滤已停止，解除接口失败。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    internal void Clear()
    {
        StopRender();
        try
        {
            if (tracking) Apply(RaptureHotbarModule.Instance(), false, 0);
        }
        catch (Exception ex) { logger?.Warning("[PvP] 恢复图标失败。{Error}", DiagnosticPrivacy.Error(ex)); }
        finally
        {
            filter.Forget();
            Found = false;
            tracking = sealRock = false;
            job = fixedIcon = raw = uiIcon = uiAction = 0;
            samples = mismatches = rendered = rawChanges = pauses = lastReported = 0;
            lastBar = -1;
            otherRawChanges = 0;
            previousRaw = 0;
            wrathButtons = null;
            cachedAction = apparentAction = outputAction = 0;
            splitImage = splitCache = splitApparent = splitOutput = 0;
            sampleAt = reportAt = 0;
            lastSeen = checkRenderAt = 0;
        }
    }

    public void Dispose()
    {
        Clear();
        try { render?.Dispose(); }
        catch (Exception ex) { logger?.Warning("[PvP] 释放图标接口失败。{Error}", DiagnosticPrivacy.Error(ex)); }
    }

    internal void Update(uint current, bool inSealRock, long now, IGameInteropProvider interop, IPluginLog log,
        IDataManager data, IGameGui gui, Dictionary<uint, uint>? buttons)
    {
        if (current != job || sealRock != inSealRock)
        {
            Clear();
            logger = log;
            job = current;
            sealRock = inSealRock;
            if (sealRock)
            {
                var skill = data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRow(PvpTargetPolicy.BasicAttack(job));
                if (!skill.IsPvP || skill.Icon == 0) throw new InvalidOperationException();
                fixedIcon = skill.Icon;
                reportAt = now + 1500;
            }
            if (sealRock && !renderUnavailable)
            {
                try
                {
                    var address = RaptureHotbarModule.Addresses.PrepareSlotForRender.Value;
                    if (address == 0) throw new NotSupportedException();
                    render ??= interop.HookFromAddress<Prepare>(address, PrepareSlot);
                    render.Enable();
                    Rendering = true;
                    checkRenderAt = now + 2500;
                    log.Information("[PvP] 尘封秘岩单体键已启用固定图标。");
                }
                catch (Exception ex)
                {
                    StopRender();
                    renderUnavailable = true;
                    log.Warning("[PvP] 单体键改用槽位过滤。{Error}", DiagnosticPrivacy.Error(ex));
                }
            }
        }
        wrathButtons = sealRock ? buttons : null;
        if (sealRock && now >= sampleAt)
        {
            sampleAt = now + 80;
            Observe(now, log, gui);
        }
        if (Rendering)
        {
            Found = lastSeen != 0 && now - lastSeen < 1000;
            if (now < checkRenderAt) return;
            checkRenderAt = now + 2500;
            // Some hotbar layouts may use another render path. Only fall back
            // for a loaded ST slot with no render samples, never run both.
            if ((lastSeen != 0 && now - lastSeen < 2500) || !HasButton(RaptureHotbarModule.Instance())) return;
            StopRender();
            filter.Forget();
            log.Information("[PvP] 未收到单体键显示数据，改用槽位过滤。");
        }
        Apply(RaptureHotbarModule.Instance(), true, now);
    }

    // Read the icon component of the displayed hotbar after the previous
    // frame. Number-array action IDs need not match the virtual command.
    private void Observe(long now, IPluginLog log, IGameGui gui)
    {
        var module = RaptureHotbarModule.Instance();
        if (module == null || !module->ModuleReady || !module->PvPHotbarsActive) return;
        var first = Math.Max(0, lastBar);
        lastBar = -1;
        for (var n = 0; n < NormalBars.Length; n++)
        {
            var index = (first + n) % NormalBars.Length;
            var bar = (AddonActionBarBase*)gui.GetAddonByName(NormalBars[index]).Address;
            if (bar == null || !bar->IsVisible || bar->IsCrossHotbar || bar->RaptureHotbarId >= 10 ||
                bar->ActionBarSlotVector.Count is <= 0 or > 16) continue;
            var slots = module->Hotbars[bar->RaptureHotbarId].Slots;
            for (var i = 0; i < Math.Min(bar->ActionBarSlotVector.Count, slots.Length); i++)
            {
                ref var s = ref slots[i];
                if (s.CommandId != PvpTargetPolicy.SingleTarget || s.CommandType != HotbarSlotType.Action) continue;
                ref var ui = ref bar->ActionBarSlotVector[i];
                if (ui.ComponentDragDrop == null || ui.ComponentDragDrop->AtkComponentIcon == null) continue;
                uiAction = (uint)ui.ActionId;
                uiIcon = ui.ComponentDragDrop->AtkComponentIcon->IconId;
                ++samples;
                if (uiIcon != fixedIcon) ++mismatches;
                lastBar = index;
                break;
            }
            if (lastBar == index) break;
        }
        if (now < reportAt) return;
        if (lastReported == 0 || lastReported != rawChanges + 1 || mismatches > 0 || samples == 0)
        {
            log.Information("[PvP] 单体图标核对 职业{Job} 目标图{Icon} 渲染{Renders} 原图{Before}/{Raw} 变化{Changes} 回跳{Returns} 暂停{Pauses} 控件{UiAction}/{UiIcon} 样本{Samples} 不同{Mismatch}",
                job, fixedIcon, rendered, previousRaw, raw, rawChanges, otherRawChanges, pauses, uiAction, uiIcon, samples, mismatches);
            if (job == PvpMachinistPolicy.Job && splitImage > 0)
                log.Information("[PvP] 原图3001共{Images}帧，同帧分裂弹2866出现在缓存{Cache}、槽位{Slot}、显示动作{Output}，最近三处技能为{A}/{B}/{C}，缓存已连接{Connected}。",
                    splitImage, splitCache, splitApparent, splitOutput, cachedAction, apparentAction, outputAction, wrathButtons != null);
            lastReported = rawChanges + 1;
        }
        reportAt = now + (rendered < 500 ? 5000 : 30000);
    }

    private static bool HasButton(RaptureHotbarModule* module)
    {
        if (module == null || !module->ModuleReady || !module->PvPHotbarsActive) return false;
        foreach (ref var bar in module->Hotbars)
        foreach (ref var slot in bar.Slots)
            if (slot.IsLoaded && slot.CommandType == HotbarSlotType.Action &&
                slot.CommandId == PvpTargetPolicy.SingleTarget && slot.ApparentSlotType == HotbarSlotType.Action &&
                slot.ApparentActionId is > 0 and < PvpTargetPolicy.SingleTarget && slot.IconId is not (0 or uint.MaxValue))
                return true;
        return false;
    }

    private void PrepareSlot(RaptureHotbarModule* module, HotbarSlot* slot, HotbarUIIntermediate* output)
    {
        render!.Original(module, slot, output);
        if (Rendering && slot != null && slot->CommandId == PvpTargetPolicy.SingleTarget)
            FilterRender(module, slot, output, Environment.TickCount64);
    }

    // Wrath resolves a single recommendation for this button. All visible
    // copies share it. Touch only the ephemeral icon after the client fills
    // the render data, never the slot, action, charges, cooldown or tooltip.
    private void FilterRender(RaptureHotbarModule* module, HotbarSlot* slot, HotbarUIIntermediate* output, long now)
    {
        if (module == null || !module->ModuleReady || !module->PvPHotbarsActive ||
            slot == null || output == null || slot->CommandId != PvpTargetPolicy.SingleTarget ||
            slot->CommandType != HotbarSlotType.Action || slot->ApparentSlotType != HotbarSlotType.Action) return;
        if (fixedIcon == 0) return;
        if (rendered++ != 0 && raw != output->IconId)
        {
            if (rawChanges > 0 && previousRaw == output->IconId) ++otherRawChanges;
            previousRaw = raw;
            ++rawChanges;
        }
        raw = output->IconId;
        // Correlate an image with actual IDs before replacing it. No call to
        // GetAdjustedActionId here: it would itself update the evidence.
        if (job == PvpMachinistPolicy.Job && raw == 3001)
        {
            ++splitImage;
            cachedAction = wrathButtons?.GetValueOrDefault(PvpTargetPolicy.SingleTarget) ?? 0;
            apparentAction = slot->ApparentActionId;
            outputAction = output->ActionId;
            if (cachedAction == 2866) ++splitCache;
            if (apparentAction == 2866) ++splitApparent;
            if (outputAction == 2866) ++splitOutput;
        }
        if (slot->ApparentActionId == 1_000_004) ++pauses;
        lastSeen = now;
        output->IconId = filter.Update(0, now, true, slot->CommandId, true, slot->ApparentActionId,
            output->IconId, fixedIcon, fresh: true);
    }

    // A live pointer is valid for this framework update only.
    private void Apply(RaptureHotbarModule* module, bool enabled, long now)
    {
        Found = false;
        if (module == null || !module->ModuleReady)
        {
            if (tracking) filter.Forget();
            tracking = false;
            return;
        }

        enabled &= module->PvPHotbarsActive;
        if (!enabled && !tracking) return;
        var index = 0;
        foreach (ref var bar in module->Hotbars)
        foreach (ref var slot in bar.Slots)
        {
            var actions = slot.CommandType == HotbarSlotType.Action && slot.ApparentSlotType == HotbarSlotType.Action;
            if (enabled && actions && slot.IsLoaded && slot.CommandId == PvpTargetPolicy.SingleTarget &&
                (sealRock || slot.ApparentActionId == 43251 || PvpMachinistPolicy.PlayerSkill(slot.ApparentActionId)))
                Found = true;
            var icon = filter.Update(index++, now, enabled && slot.IsLoaded, slot.CommandId, actions,
                slot.ApparentActionId, slot.IconId, fixedIcon);
            if (icon != slot.IconId) slot.IconId = icon;
        }
        tracking = enabled;
    }
}

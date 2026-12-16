using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using Gearset = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule;
using static LocalToolkit.AutoGearsetPlan;
using static LocalToolkit.AutoGearsetSync;

namespace LocalToolkit;

internal sealed unsafe partial class AutoGearsetModule
{
    private readonly record struct GearView(ushort Glasses, ushort Accessory, Gearset.GearsetFlag Display)
    {
        private const Gearset.GearsetFlag Mask = Gearset.GearsetFlag.HeadgearVisible |
            Gearset.GearsetFlag.WeaponsVisible | Gearset.GearsetFlag.VisorEnabled;

        internal static GearView Saved(Gearset.GearsetEntry* entry) =>
            new(entry->GlassesIds[0], entry->GlassesIds[1], entry->Flags & Mask);

        internal static GearView Current(Character* player)
        {
            ref var draw = ref player->DrawData;
            var flags = (Gearset.GearsetFlag)0;
            if (!draw.IsHatHidden) flags |= Gearset.GearsetFlag.HeadgearVisible;
            if (!draw.IsWeaponHidden) flags |= Gearset.GearsetFlag.WeaponsVisible;
            if (draw.IsVisorToggled) flags |= Gearset.GearsetFlag.VisorEnabled;
            return new(draw.GlassesIds[0], draw.GlassesIds[1], flags);
        }
    }

    // CN Character.uld: update button 18 under header 11. This is a read-only observation.
    // A closed panel, a changed layout or a missing node never means "button disabled".
    private bool? UpdateButton()
    {
        var panel = gameGui.GetAddonByName("Character");
        if (panel.Address == 0 || !panel.IsReady || !panel.IsVisible ||
            AtkUnitBase.MemberFunctionPointers.GetComponentButtonById == null ||
            AtkComponentBase.MemberFunctionPointers.GetComponentType == null) return null;
        var addon = (AtkUnitBase*)panel.Address;
        var button = addon->GetComponentButtonById(18);
        if (button == null || button->OwnerNode == null || button->OwnerNode->NodeId != 18 ||
            button->GetComponentType() != ComponentType.Button) return null;
        var node = &button->OwnerNode->AtkResNode;
        if ((node->NodeFlags & NodeFlags.Visible) == 0 || node->ParentNode == null ||
            node->ParentNode->NodeId != 11 || (node->ParentNode->NodeFlags & NodeFlags.Visible) == 0) return null;
        return button->IsEnabled;
    }

    private static bool OriginalSet(Request r, Gearset.GearsetEntry* entry)
    {
        if (entry->BannerIndex != r.Banner || !entry->Name.SequenceEqual(r.SetName) ||
            GearView.Saved(entry) != r.RegisteredView) return false;
        for (var i = 0; i < Count; i++)
            if (GearDetails.Registered(ref entry->Items[i]) != r.Before[i]) return false;
        return true;
    }

    private static GearMismatch Compare(Request r, Gearset.GearsetEntry* entry, bool? button)
    {
        var result = GearMismatch.None;
        for (var i = 0; i < Count; i++)
            result |= r.Worn[i].Compare(GearDetails.Registered(ref entry->Items[i]));
        var view = GearView.Saved(entry);
        return Difference(result, view.Glasses != r.View.Glasses || view.Accessory != r.View.Accessory,
            view.Display != r.View.Display, button);
    }

    private void SyncSet(Request r, Gearset.GearsetEntry* entry, long now)
    {
        if (now - r.Started < 1500 || now - r.StableSince < SettleMs) return;
        for (var i = 0; i < Count; i++)
        {
            // Do not replace a saved item with an unrelated piece left by an incomplete switch.
            if (!SlotConfirmed(i, r.Saved, r.Live, r.Plan!.Sources[i]))
            {
                Finish(r, "切换后的穿戴与套装不符，未覆盖套装。");
                return;
            }
        }
        var button = UpdateButton();
        var delta = Compare(r, entry, button);
        if (!NeedsUpdate(r.Changed, delta))
        {
            Finish(r, button == false ? "套装一致，更新按钮已停用。" : "套装记录与穿戴一致，未读取到更新按钮。");
            return;
        }
        Save(r, now, delta);
    }

    private void Save(Request r, long now, GearMismatch delta)
    {
        var agent = AgentGearSet.Instance();
        if (agent == null || disposed || !preferences.Current.AutoBestGearset || Volatile.Read(ref pending) != r) return;
        r.LastSave = now;
        r.Attempts++;
        Status = "正在确认游戏的套装更新结果。";
        log.Information("[自动最强装备] 请求更新套装，换装 {Count} 件，差异 {Difference}，第 {Attempt} 次。",
            r.Changed, delta, r.Attempts);
        // Use the gearset agent, never the create-if-missing operation or direct UI state writes.
        if (!agent->UpdateGearset(r.Index))
            Finish(r, "游戏拒绝更新套装，请检查当前装备。");
    }

    private void VerifySave(Request r, Gearset.GearsetEntry* entry, long now)
    {
        var elapsed = now - r.LastSave;
        if (elapsed < VerifyMs || now - r.StableSince < SettleMs) return;
        if (!r.Live.AsSpan().SequenceEqual(r.Plan!.Target))
        {
            Finish(r, "保存期间穿戴发生变化，已停止复核。");
            return;
        }
        var button = UpdateButton();
        var delta = Compare(r, entry, button);
        if (Confirmed(delta, button))
        {
            var result = r.Changed == 0 ? "已同步套装" : $"已更换 {r.Changed} 件兵装库装备并同步套装";
            Finish(r, result + (button == false ? "，更新按钮已停用。" : "，已核对装备记录，未读取到按钮。"));
            return;
        }
        // Only retry a still-enabled button once, without overwriting subsequent edits.
        if (!r.ChangedSinceSave && CanRetry(r.Attempts, elapsed, button == true) &&
            (OriginalSet(r, entry) || (delta & ~GearMismatch.Display) == GearMismatch.Button && entry->Name.SequenceEqual(r.SetName) &&
                entry->BannerIndex == r.Banner))
        {
            Save(r, now, delta);
            return;
        }
        if (elapsed >= 2300)
        {
            log.Information("[自动最强装备] 套装复核差异 {Difference}。", delta);
            Finish(r, button == true ? "更新套装按钮仍可用，未确认同步。" : "套装仍有差异，未确认同步。");
        }
    }
}

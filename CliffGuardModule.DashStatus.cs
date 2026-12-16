using System.Numerics;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace LocalToolkit;

internal sealed unsafe partial class CliffGuardModule
{
    private Hook<ActionManager.Delegates.GetActionStatus>? statusHook;
    private volatile uint unavailableDashes;
    private bool statusFailed;
    private readonly Dictionary<uint, string> dashNames = [];

    internal bool IsUnavailable(uint action) => CliffDash.Unavailable(unavailableDashes, action);

    internal string DashName(uint action)
    {
        if (dashNames.TryGetValue(action, out var cached)) return cached;
        string? name = null;
        try { name = data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(action)?.Name.ExtractText(); }
        catch (Exception ex) { log.Warning("[悬崖保护] 无法读取位移技能名称。{Error}", DiagnosticPrivacy.Error(ex)); }
        return dashNames[action] = string.IsNullOrWhiteSpace(name) ? $"技能 {action}" : $"{name}（{action}）";
    }

    internal static string DirectionName(DashDirection direction) => direction switch
    {
        DashDirection.CharacterForward => "角色前方",
        DashDirection.CharacterBackward => "角色后方",
        DashDirection.CameraForward => "镜头前方",
        DashDirection.CameraBackward => "镜头后方",
        _ => "自动（技能原方向）",
    };

    private static bool UsesCamera(DashDirection mode) =>
        mode is DashDirection.CameraForward or DashDirection.CameraBackward;

    private static float? CameraAzimuth()
    {
        var cameras = CameraManager.Instance();
        if (cameras == null) return null;
        var camera = cameras->GetActiveCamera();
        if (camera == null) return null;
        // Match the view recorded by BossMod. When almost vertical the
        // horizontal projection can vanish, so use the game's yaw instead.
        var render = camera->SceneCamera.RenderCamera;
        if (render != null)
        {
            Matrix4x4 view = render->ViewMatrix;
            var lengthSquared = view.M13 * view.M13 + view.M33 * view.M33;
            if (float.IsFinite(lengthSquared) && lengthSquared > 0.000001f)
                return MathF.Atan2(view.M13, view.M33);
        }
        return float.IsFinite(camera->DirH) ? camera->DirH : null;
    }

    // Called only while the floor is known and the built-in skill guard owns
    // action routing. Do not read game objects inside hotbar status queries.
    private void RefreshStatus(Vector3 position, float rotation, uint job)
    {
        if (statusFailed) return;
        try
        {
            if (statusHook == null)
            {
                if (ActionManager.Addresses.GetActionStatus.Value == 0 ||
                    ActionManager.MemberFunctionPointers.GetAdjustedActionId == null)
                    throw new InvalidOperationException("未找到技能可用性接口。");
                statusHook = interop.HookFromAddress<ActionManager.Delegates.GetActionStatus>(
                    ActionManager.Addresses.GetActionStatus.Value, GetActionStatus);
                statusHook.Enable();
                log.Information("[悬崖保护] 已接入位移技能可用性检查。");
            }
            var manager = ActionManager.Instance();
            if (manager == null) return;
            var config = Preferences.Current;
            var origin = new Vector2(position.X, position.Z);
            var actions = CliffDash.DirectionalActions;
            float? azimuth = null;
            uint mask = 0;
            for (int index = 0; index < actions.Length; ++index)
            {
                uint action = actions[index];
                var required = CliffDash.RequiredJob(action);
                if (required != 0 && job != required) continue;
                var mode = config.DirectionFor(action);
                if (UsesCamera(mode)) azimuth ??= CameraAzimuth();
                // Only query adjusted buttons for this job. Duty actions already
                // have concrete IDs, and other jobs may have their own routing.
                if (CliffGuardPolicy.WouldDashOut(arena, action, origin, rotation, null, null, null, mode, azimuth, position.Y, sample)
                    && (required == 0 || manager->GetAdjustedActionId(action) == action))
                    mask |= 1u << index;
            }
            unavailableDashes = mask;
        }
        catch (Exception ex)
        {
            statusFailed = true;
            log.Warning("[悬崖保护] 可用性检查暂停，保留请求和执行时的拦截。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    private uint GetActionStatus(ActionManager* self, ActionType type, uint action, ulong target,
        bool checkRecastActive, bool checkCastingActive, uint* extra)
    {
        var original = statusHook!.Original(self, type, action, target, checkRecastActive, checkCastingActive, extra);
        return type == ActionType.Action ? CliffDash.FilterStatus(original, unavailableDashes, action) : original;
    }

    private void ReleaseStatus()
    {
        unavailableDashes = 0;
        statusHook?.Dispose();
        statusHook = null;
        statusFailed = false;
    }
}

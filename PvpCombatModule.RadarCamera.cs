using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    internal bool TryRadarCamera(out Vector2 forward)
    {
        forward = default;
        if (disposed || framework == null || framework.IsFrameworkUnloading ||
            client == null || !client.IsLoggedIn || condition == null ||
            condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
            condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.WatchingCutscene78] ||
            condition[ConditionFlag.OccupiedInCutSceneEvent]) return false;

        // Slot 0 is the gameplay camera. Do not use the lobby, spectator or cutscene camera.
        var control = Control.StaticAddressPointers.pInstance;
        if (control == null || control->CameraManager.ActiveCameraIndex != 0) return false;
        var camera = control->CameraManager.Camera;
        if (camera == null) return false;
        var render = camera->SceneCamera.RenderCamera;
        return render != null && RadarViewDirection(render->ViewMatrix, out forward);
    }

    private static bool RadarViewDirection(in Matrix4x4 view, out Vector2 forward)
    {
        // The view matrix's third column points back toward the camera.
        // World X is east, world Z is south. Looking north therefore gives (0, -1).
        forward = default;
        var direction = new Vector2(-view.M13, -view.M33);
        var horizontal = direction.LengthSquared();
        if (!float.IsFinite(horizontal)) return false;
        if (horizontal <= 1e-6f)
        {
            // Looking straight down: derive the map's up vector from screen right.
            if (!(MathF.Abs(view.M23) is > .99f and < 1.01f)) return false;
            direction = new(view.M31, -view.M11);
            horizontal = direction.LengthSquared();
        }
        if (horizontal is not (> 1e-6f and <= 1.01f)) return false;
        forward = direction / MathF.Sqrt(horizontal);
        return true;
    }
}
using System.Numerics;
using LocalToolkit;
using static LocalToolkit.CliffGuardPolicy;

internal static class DashDirectionTests
{
    internal static void Run(Action<bool, string> check)
    {
        const uint jump = 94;
        var lower = ShinryuFloor.Resolve(730, new(0, -380, 0), 0)!.Value;
        check(AllowsPhase(730, false, true), "pre-pull jumps with out-of-combat protection");
        check(!AllowsPhase(730, false, false), "respect combat-only protection");

        // Three pre-pull jumps off the west edge. In the last one movement had
        // stopped before the action request. The camera still determined travel.
        var samples = new (Vector2 Origin, float Before, float Camera, float After, Vector2? Input)[]
        {
            (new(-24.550016f, .343047f), -1.5963373f, 1.5243114f, 1.5243113f, new(-1, 0)),
            (new(-25.752798f, -21.875261f), -1.6130891f, 1.5285034f, 1.5285037f, new(-1, 0)),
            (new(-25.012945f, -.4782759f), -1.6738305f, 1.4677620f, 1.4677622f, null),
        };
        foreach (var (origin, before, camera, after, input) in samples)
        {
            bool Block(float facing, DashDirection mode, float? azimuth) =>
                WouldDashOut(lower, jump, origin, facing, null, null, input, mode, azimuth);

            check(!Block(before, DashDirection.Game, camera), $"native jump would land inside from {origin}");
            check(Block(after, DashDirection.Game, camera), $"observed facing would land outside from {origin}");
            check(Block(before, DashDirection.CameraForward, camera), $"anticipate camera turn from {origin}");
            check(Block(after, DashDirection.CameraForward, camera), $"already turned from {origin}");
            check(!Block(before, DashDirection.CameraBackward, camera), $"reverse camera jump inside from {origin}");
            check(!Block(after, DashDirection.CameraForward, camera + MathF.PI), $"turn camera inward from {origin}");
            check(Block(before, DashDirection.CharacterForward, camera + MathF.PI), $"character forward from {origin}");
            check(!Block(before, DashDirection.CharacterBackward, camera), $"character backward from {origin}");
            check(!Block(before, DashDirection.CameraForward, null), $"no camera, native safe jump from {origin}");
            check(Block(after, DashDirection.CameraBackward, null), $"no camera, native unsafe jump from {origin}");
        }

        // One observed safe jump across the upper deck. The lower deck's
        // missing tiles should never affect this landing.
        var upper = ShinryuFloor.Resolve(730, new(-.13996916f, 619.99994f, 9.052049f), 1 << 4)!.Value;
        var start = new Vector2(-.13996916f, 9.052049f);
        check(!UnsafeLanding(upper, start, new(-9.291733f, -2.7474604f)), "safe upper-deck landing");
        check(!WouldDashOut(upper, jump, start, -2.4819045f, null, null, null,
            DashDirection.CameraForward, .6596885f), "safe camera jump across the upper deck");

        // Azimuth zero sends a camera-forward jump north, including from rest.
        var broken = ShinryuFloor.Resolve(730, new(0, -380, 0), 1 << 1)!.Value;
        bool CameraJump(CliffArena deck, float azimuth) =>
            WouldDashOut(deck, jump, Vector2.Zero, MathF.PI / 2, null, null, null,
                DashDirection.CameraForward, azimuth);
        check(!CameraJump(lower, 0), "intact north tile");
        check(CameraJump(broken, 0), "camera jump north while facing east");
        check(!CameraJump(broken, MathF.PI), "camera turned south before execution");
        check(!CameraJump(broken, MathF.PI / 2), "camera turned west before execution");
        check(!WouldDashOut(broken, jump, new(0, -16), 0, null, null, null,
            DashDirection.CameraForward, MathF.PI), "allow a jump back from a missing tile");
    }
}

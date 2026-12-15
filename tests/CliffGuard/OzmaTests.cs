using System.Numerics;
using LocalToolkit;
using static LocalToolkit.CliffGuardPolicy;

internal static class OzmaTests
{
    internal static void Run(CliffArena arena, Action<bool, string> check)
    {
        var c = new Vector2(280, -410);
        const float frame = 1f / 60;
        bool Leave(Vector2 offset, Vector2 direction, float dt = frame) =>
            WouldLeave(arena, c + offset, direction, dt);

        check(arena.IsOzma && arena == OzmaFloor.Arena, "Ozma-specific bounds");
        var boss = new Vector3(279.988f, -446, -410.025f);
        check(OzmaFloor.IsBoss(5472, boss, false), "live Ozma before combat");
        check(OzmaFloor.IsBoss(5472, boss with { Y = -445.03f }, false), "Ozma after Black Hole");
        check(!OzmaFloor.IsBoss(5472, boss, true) && !OzmaFloor.IsBoss(9020, boss, false), "release on death and ignore helper");
        check(!OzmaFloor.IsBoss(5472, boss + new Vector3(50, 0, 0), false), "boss must be centered");
        check(!OzmaFloor.OnDeck(new(280.17f, -437.18f, -374.02f)), "entry above the floor");
        check(!OzmaFloor.OnDeck(new(275.27f, -435.15f, -381.10f)), "Black Hole ascent");
        check(!OzmaFloor.OnDeck(new(328.12f, -268.57f, 273.47f)), "Black Hole destination");
        check(!OzmaFloor.OnDeck(new(280, -444.9f, -410)), "void at centre");
        check(!OzmaFloor.OnDeck(new(280, -494.8f, -390)), "already fallen");
        check(!OzmaFloor.OnDeck(new(260, float.NaN, -410)), "invalid floor height");
        check(!OzmaFloor.OnDeck(new(-244, -444.9f, -56)), "unrelated area at similar elevation");
        check(OzmaFloor.OnDeck(new(280.02f, -444.9f, -379.17f)), "entry landing");
        check(OzmaFloor.OnDeck(new(308.4f, -444.7f, -426.54f)), "return landing");

        // Local replay samples just before each fall, with the observed movement direction.
        var first = new Vector3(262.8163f, -444.9456f, -402.9065f);
        var second = new Vector3(288.662f, -444.9f, -417.9368f);
        check(OzmaFloor.OnDeck(first) && WouldLeave(arena, new(first.X, first.Z), new(-.0147f, -.2014f), frame),
            "pre-pull fall across inner ring");
        check(OzmaFloor.OnDeck(second) && WouldLeave(arena, new(second.X, second.Z), -Vector2.UnitX, frame),
            "combat fall off the rotated platform");
        check(!WouldLeave(arena, new(second.X, second.Z), Vector2.UnitX, frame), "back away from the rotated edge");

        for (var i = 0; i < 360; i++)
        {
            var theta = i * MathF.PI / 180;
            var unit = new Vector2(MathF.Cos(theta), MathF.Sin(theta));
            check(!Leave(unit * 22, new(-unit.Y, unit.X), .2f), "continuous ring including all platform joints");
        }
        foreach (var u in new[] { Vector2.UnitX, -Vector2.UnitX, -Vector2.UnitY })
        {
            var tangent = new Vector2(-u.Y, u.X);
            check(Leave(u * 18.6f, -u) && Leave(u * 25.4f, u), "both exposed ring edges");
            check(!Leave(u * 18.6f, u) && !Leave(u * 25.4f, -u), "walk away from either edge");
            check(!Leave(u * 18.6f, tangent) && !Leave(u * 25.4f, tangent), "follow ring");
            check(!Leave(u * 18.4f, u) && !Leave(u * 25.6f, -u), "allow recovery from outside");
            check(Leave(u * 19.2f, -u, .2f) && !Leave(u * 19.2f, -u), "slow frames increase lead");
            check(UnsafeLanding(arena, c + u * 22, c + u * 18) && UnsafeLanding(arena, c + u * 22, c + u * 26),
                "dangerous ring landings");
        }

        foreach (var angle in new[] { 0f, 2 * MathF.PI / 3, -2 * MathF.PI / 3 })
        {
            var axis = new Vector2(MathF.Sin(angle), MathF.Cos(angle));
            var side = new Vector2(axis.Y, -axis.X);
            Vector2 At(float d, float w = 0) => d * axis + w * side;
            check(Leave(At(11.45f), -axis) && Leave(At(36.45f), axis), "inner and outer platform ends");
            check(!Leave(At(11.45f), axis) && !Leave(At(36.45f), -axis), "back away from platform ends");
            check(Leave(At(15, 5.4f), side) && Leave(At(30, -5.4f), -side), "exposed platform sides");
            check(!Leave(At(22, 5.4f), side) && !Leave(At(22, -5.4f), -side), "platform to ring");
            check(!Leave(At(22, 5.6f), -side) && !Leave(At(22, -5.6f), side), "ring to platform");
            check(!Leave(At(18.6f), -axis) && !Leave(At(25.4f), axis), "radial passage across joins");
            check(Leave(At(17.3f, 5.4f), axis + side, .2f), "short diagonal gap at inner joint");
            check(Leave(At(25.2f, 5.45f), side - axis, .2f), "short diagonal gap at outer joint");
            check(Leave(At(36.45f, -5.4f), axis - side), "diagonal outer platform corner");
            check(!Leave(At(30, 5.6f), -side), "outside platform can return");
            check(!UnsafeLanding(arena, c + At(15), c + At(11.355f)), "exact platform edge");
            check(WouldDashOut(arena, 24401, c + At(25), angle, null, null, null), "facing dash beyond far edge");
            check(WouldDashOut(arena, 94, c + At(25), angle, null, null, null), "backstep into centre");
            check(!WouldDashOut(arena, 94, c + At(30), angle, null, null, null), "backstep along platform");
            check(WouldDashOut(arena, 2262, c + At(15), 0, null, c + At(15, 7), null), "ground dash into gap");
            check(!WouldDashOut(arena, 2262, c + At(15), 0, null, c + At(19, 7), null), "dash across gap onto ring");
            var start = c + At(27);
            check(WouldDashOut(arena, 25762, start, 0, CliffDash.TargetContact(start, c, .5f, 10), null, null),
                "target dash contact in central void");
            check(!WouldDashOut(arena, 25762, start, 0, CliffDash.TargetContact(start, c, .5f, 12), null, null),
                "target dash contact on platform");
        }
    }
}

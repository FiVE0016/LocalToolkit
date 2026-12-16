using System.Numerics;
using LocalToolkit;

internal static class PlacementTests
{
    internal static void Run(Action<bool, string> check)
    {
        var view = new Vector2(-1280, 60);
        var area = new Vector2(1280, 720);
        var tip = view + new Vector2(40, 60);
        var size = new Vector2(360, 400);
        var card = new Vector2(240, 176);
        var mouse = tip - new Vector2(18, 10);
        bool Place(Vector2 at, Vector2 box, Vector2 cursor, out Vector2 p) =>
            MarketPlacement.TryPlace(view, area, at, box, card, cursor, 16, out p);

        check(Place(tip, size, mouse, out var p) && p.X >= tip.X + size.X && p.Y == tip.Y,
            "Default placement to the right on an offset viewport");
        var edge = view + area - size;
        check(Place(edge, size, mouse, out p) && p.X + card.X <= edge.X, "Use the left side near the right edge");
        check(Place(tip, new(1200, 200), mouse, out p) && p.Y >= tip.Y + 200, "Move below wide tooltips");
        check(Place(tip + new Vector2(0, 400), new(1200, 200), mouse, out p) && p.Y + card.Y <= tip.Y + 400,
            "Move above a wide tooltip aligned to the bottom");
        var cursorOnRight = tip + new Vector2(size.X + 80, 20);
        check(Place(tip, size, cursorOnRight, out p) && p.Y > cursorOnRight.Y, "Avoid cursor on the only free side");
        check(!Place(view, area, mouse, out _), "Hide if no space outside the item detail");
        check(!Place(tip, new(float.NaN, 50), mouse, out _) && !Place(tip, Vector2.Zero, mouse, out _) &&
            !Place(view + area, size, mouse, out _), "Skip invalid or offscreen item bounds");
        check(!MarketPlacement.TryPlace(view, new(212, 120), tip, size, card, mouse, 16, out _),
            "Skip displays smaller than the card");

        var fit = true;
        var wide = new Vector2(1520, 900);
        foreach (var scale in new[] { .75f, 1f, 1.5f, 2f })
        for (var x = 0; x <= 900; x += 60)
        for (var y = 0; y <= 320; y += 40)
        {
            var at = view + new Vector2(x, y);
            var bounds = card * scale;
            var pointer = at - new Vector2(15);
            if (!MarketPlacement.TryPlace(view, wide, at, size, bounds, pointer, 16 * scale, out p))
            {
                fit = false;
                continue;
            }
            var end = p + bounds;
            fit &= p.X > view.X && p.Y > view.Y && end.X < view.X + wide.X && end.Y < view.Y + wide.Y &&
                (end.X <= at.X || p.X >= at.X + size.X || end.Y <= at.Y || p.Y >= at.Y + size.Y) &&
                (pointer.X < p.X || pointer.X > end.X || pointer.Y < p.Y || pointer.Y > end.Y);
        }
        check(fit, "Scaled cards stay inside the viewport without covering the item or pointer");
    }
}

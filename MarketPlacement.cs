using System.Numerics;

namespace LocalToolkit;

internal static class MarketPlacement
{
    // All coordinates use the same (possibly offset) ImGui viewport.
    internal static bool TryPlace(Vector2 view, Vector2 area, Vector2 tip, Vector2 size,
        Vector2 card, Vector2 mouse, float em, out Vector2 position)
    {
        position = default;
        if (!(float.IsFinite(em) && em > 0 && Positive(area) && Positive(size) && Positive(card)) ||
            !Finite(view) || !Finite(tip)) return false;

        var end = view + area;
        var far = tip + size;
        var gap = MathF.Ceiling(em * .45f);
        var min = view + new Vector2(gap);
        var max = end - card - new Vector2(gap);
        if (!Finite(max) || !Finite(far) || min.X > max.X || min.Y > max.Y ||
            far.X <= view.X || far.Y <= view.Y || tip.X >= end.X || tip.Y >= end.Y) return false;

        var aligned = Vector2.Clamp(tip, min, max);
        Span<Vector2> options = stackalloc Vector2[4]
        {
            new(far.X + gap, aligned.Y),
            new(tip.X - gap - card.X, aligned.Y),
            new(aligned.X, far.Y + gap),
            new(aligned.X, tip.Y - gap - card.Y),
        };
        var cursor = 1.25f * em;
        for (var i = 0; i < options.Length; ++i)
        {
            var p = options[i];
            if (p.X < min.X || p.X > max.X || p.Y < min.Y || p.Y > max.Y) continue;
            if (mouse.X > p.X - cursor && mouse.X < p.X + card.X + cursor &&
                mouse.Y > p.Y - cursor && mouse.Y < p.Y + card.Y + cursor)
            {
                // Keep the same side but slide along the edge to clear the cursor.
                if (i < 2)
                {
                    p.Y = mouse.Y + cursor;
                    if (p.Y > max.Y) p.Y = mouse.Y - cursor - card.Y;
                    if (p.Y < min.Y) continue;
                }
                else
                {
                    p.X = mouse.X + cursor;
                    if (p.X > max.X) p.X = mouse.X - cursor - card.X;
                    if (p.X < min.X) continue;
                }
            }
            position = p;
            return true;
        }
        return false;
    }

    private static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);
    private static bool Positive(Vector2 v) => Finite(v) && v.X > 0 && v.Y > 0;
}

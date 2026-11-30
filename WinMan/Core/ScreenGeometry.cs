using System;
using System.Collections.Generic;
using System.Numerics;

namespace LocalToolkit.WinMan.Core;

public readonly record struct ScreenRect(float X, float Y, float Width, float Height)
{
    public Vector2 Position => new(X, Y);
    public Vector2 Size => new(Width, Height);
    public float Right => X + Width;
    public float Bottom => Y + Height;
    public Vector2 Center => new((float)((double)X + Width / 2d), (float)((double)Y + Height / 2d));
}

/// <summary>Coordinates are already in the caller's common screen coordinate system.</summary>
public static class ScreenGeometry
{
    /// <summary>
    /// Prefer the work area containing most of the window. When the window is off all
    /// displays, use the nearest work-area center. Ties keep the first matching area.
    /// Empty or wholly invalid monitor lists leave the window unchanged.
    /// </summary>
    public static ScreenRect SelectWorkArea(ScreenRect window, IReadOnlyList<ScreenRect> areas)
    {
        ArgumentNullException.ThrowIfNull(areas);
        var found = false;
        var selected = window;
        var bestIntersection = -1d;
        var bestDistance = double.PositiveInfinity;
        var usableWindow = IsUsable(window);

        foreach (var area in areas)
        {
            if (!IsUsable(area)) continue;
            if (!usableWindow) return area;

            var overlapWidth = Math.Max(0d, Math.Min((double)window.X + window.Width, (double)area.X + area.Width) - Math.Max(window.X, area.X));
            var overlapHeight = Math.Max(0d, Math.Min((double)window.Y + window.Height, (double)area.Y + area.Height) - Math.Max(window.Y, area.Y));
            var intersection = overlapWidth * overlapHeight;
            var centerDx = ((double)window.X + window.Width / 2d) - ((double)area.X + area.Width / 2d);
            var centerDy = ((double)window.Y + window.Height / 2d) - ((double)area.Y + area.Height / 2d);
            var distance = centerDx * centerDx + centerDy * centerDy;

            if (!found || intersection > bestIntersection || (intersection == bestIntersection && distance < bestDistance))
            {
                found = true;
                selected = area;
                bestIntersection = intersection;
                bestDistance = distance;
            }
        }

        return selected;
    }

    /// <summary>
    /// Snap only a nearby edge, once on each axis. Do not recover off-screen windows
    /// here: that would resist a user's cross-monitor drag. Invalid input is a no-op.
    /// </summary>
    public static ScreenRect SnapToWorkArea(ScreenRect window, ScreenRect area, float threshold)
    {
        if (!IsUsable(window) || !IsUsable(area) || !float.IsFinite(threshold) || threshold < 0)
            return window;

        return window with
        {
            X = SnapAxis(window.X, window.Width, area.X, area.Width, threshold),
            Y = SnapAxis(window.Y, window.Height, area.Y, area.Height, threshold),
        };
    }

    /// <summary>
    /// Explicit recovery fits a window to one work area. If a requested minimum is
    /// larger than that display, the work area wins. Corrupt saved geometry receives
    /// finite defaults; this method does not need DPI, native windows or game state.
    /// </summary>
    public static ScreenRect RecoverToWorkArea(ScreenRect window, ScreenRect area, Vector2 minimum)
    {
        var areaX = FiniteOr(area.X, FiniteOr(window.X, 0));
        var areaY = FiniteOr(area.Y, FiniteOr(window.Y, 0));
        var areaWidth = PositiveOr(area.Width, PositiveOr(window.Width, 640));
        var areaHeight = PositiveOr(area.Height, PositiveOr(window.Height, 480));
        var minWidth = Math.Min(PositiveOr(minimum.X, 1), areaWidth);
        var minHeight = Math.Min(PositiveOr(minimum.Y, 1), areaHeight);
        var width = Math.Clamp(PositiveOr(window.Width, Math.Min(640, areaWidth)), minWidth, areaWidth);
        var height = Math.Clamp(PositiveOr(window.Height, Math.Min(480, areaHeight)), minHeight, areaHeight);

        // Double intermediates avoid overflow when a saved finite coordinate is huge.
        var x = Math.Clamp((double)FiniteOr(window.X, areaX), areaX, (double)areaX + areaWidth - width);
        var y = Math.Clamp((double)FiniteOr(window.Y, areaY), areaY, (double)areaY + areaHeight - height);
        return new ScreenRect(ToFiniteFloat(x), ToFiniteFloat(y), width, height);
    }

    public static bool AreClose(ScreenRect a, ScreenRect b, float epsilon = 0.5f)
    {
        if (!HasFiniteComponents(a) || !HasFiniteComponents(b) || !float.IsFinite(epsilon) || epsilon < 0)
            return false;

        return Math.Abs((double)a.X - b.X) <= epsilon
            && Math.Abs((double)a.Y - b.Y) <= epsilon
            && Math.Abs((double)a.Width - b.Width) <= epsilon
            && Math.Abs((double)a.Height - b.Height) <= epsilon;
    }

    private static float SnapAxis(float origin, float size, float areaOrigin, float areaSize, float threshold)
    {
        var nearDistance = Math.Abs((double)origin - areaOrigin);
        var farDistance = Math.Abs(((double)origin + size) - ((double)areaOrigin + areaSize));
        if (nearDistance > threshold && farDistance > threshold) return origin;

        // A wide window can be close to both edges. Choose one, rather than clamping
        // left and then right; after the snap its chosen edge has zero distance.
        return nearDistance <= farDistance
            ? areaOrigin
            : ToFiniteFloat((double)areaOrigin + areaSize - size);
    }

    private static bool HasFiniteComponents(ScreenRect rect) =>
        float.IsFinite(rect.X) && float.IsFinite(rect.Y) && float.IsFinite(rect.Width) && float.IsFinite(rect.Height);

    private static bool IsUsable(ScreenRect rect) => HasFiniteComponents(rect) && rect.Width > 0 && rect.Height > 0;
    private static float FiniteOr(float value, float fallback) => float.IsFinite(value) ? value : fallback;
    private static float PositiveOr(float value, float fallback) => float.IsFinite(value) && value > 0 ? value : fallback;
    private static float ToFiniteFloat(double value) => (float)Math.Clamp(value, -float.MaxValue, float.MaxValue);
}

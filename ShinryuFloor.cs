using System.Numerics;

namespace LocalToolkit;

// The three decks overlap in XZ. Use the player's elevation, not the boss's phase:
// a player can reach the final deck before the tail disappears.
internal struct ShinryuFloor
{
    internal const uint PlatformId = 2007457;
    private ushort seen;
    private ushort broken;
    private ushort ambiguous;

    internal static bool HasGrid(uint territory) => territory is 730 or 1372;
    internal static bool IsShinryu(uint territory) => territory == 679 || HasGrid(territory);
    internal static bool IsLower(float y) => MathF.Abs(y + 380) <= 2;
    internal static bool IsUpper(float y) => MathF.Abs(y - 620) <= 2;
    internal static bool SameDeck(float y, float destinationY) =>
        (IsLower(y) && IsLower(destinationY)) || (IsUpper(y) && IsUpper(destinationY));

    internal static CliffArena? Resolve(uint territory, Vector3 position, ushort holes)
    {
        if (!IsShinryu(territory)) return CliffArena.For(territory);
        if (IsLower(position.Y))
            return HasGrid(territory) ? new CliffArena(0, 0, 30, false) { BrokenTiles = holes } : CliffArena.For(679);
        if (!IsUpper(position.Y)) return null; // transition, tail and back
        if (HasGrid(territory) && MathF.Abs(position.Z + 80) <= 20)
            return new CliffArena(0, -80, 20, false);
        return MathF.Abs(position.Z) <= 30 ? new CliffArena(0, 0, 30, false) : null;
    }

    // Territories 730 and 1372, lower deck, row-major from NW. The centre is the last layout
    // object, not the fifth. 7068760 shares the same BaseId and also sits inside
    // the centre tile, but it is a separate effect, not a second floor.
    internal static int TileIndex(uint layoutId) => layoutId switch
    {
        7068709 => 0, 7068710 => 1, 7068711 => 2,
        7068712 => 3, 7068717 => 4, 7068713 => 5,
        7068714 => 6, 7068715 => 7, 7068716 => 8,
        _ => -1,
    };

    // Dalamud exposes the raw event origin, which can be several units away from
    // the visual centre. Validate it against the identified cell, never snap it.
    // Each refresh starts empty so stale tiles cannot survive a wipe or a slot reuse.
    internal void Observe(uint layoutId, Vector3 raw, ushort state)
    {
        var index = TileIndex(layoutId);
        if (index < 0 || state is not (1 or 2 or 4) || !float.IsFinite(raw.Y) ||
            MathF.Abs(raw.Y + 380) > 0.1f) return;
        var delta = Vector2.Abs(new Vector2(raw.X, raw.Z) - Center(index));
        if (!(delta.X < 10 && delta.Y < 10)) return;
        var bit = (ushort)(1 << index);
        if ((seen & bit) != 0) ambiguous |= bit;
        seen |= bit;
        if (state == 2) broken |= bit; // 1 = intact, 4 = cracked but traversable
    }

    internal readonly int Observed => BitOperations.PopCount((uint)(seen & ~ambiguous));
    // All nine objects change state during the forced transfer, with no walkable deck left.
    internal readonly ushort Holes => broken == 0x1ff ? (ushort)0 : (ushort)(broken & ~ambiguous);

    private static Vector2 Center(int i) => new((i % 3 - 1) * 20, (i / 3 - 1) * 20);

    internal static bool InHole(ushort holes, Vector2 p)
    {
        while (holes != 0)
        {
            var d = Vector2.Abs(p - Center(BitOperations.TrailingZeroCount((uint)holes)));
            if (d.X < 10 && d.Y < 10) return true;
            holes &= (ushort)(holes - 1);
        }
        return false;
    }

    // Test the full walking step. A diagonal can clip a missing corner even when its endpoint is safe.
    internal static bool EntersHole(ushort holes, Vector2 p, Vector2 step)
    {
        while (holes != 0)
        {
            var d = p - Center(BitOperations.TrailingZeroCount((uint)holes));
            holes &= (ushort)(holes - 1);
            if (MathF.Abs(d.X) < 10 && MathF.Abs(d.Y) < 10) continue; // allow escape
            float enter = 0, exit = 1;
            if (Intersects(d.X, step.X, ref enter, ref exit) &&
                Intersects(d.Y, step.Y, ref enter, ref exit)) return true;
        }
        return false;
    }

    private static bool Intersects(float pos, float step, ref float enter, ref float exit)
    {
        if (MathF.Abs(step) < 0.00001f) return MathF.Abs(pos) < 10;
        var a = (-10 - pos) / step;
        var b = (10 - pos) / step;
        enter = MathF.Max(enter, MathF.Min(a, b));
        exit = MathF.Min(exit, MathF.Max(a, b));
        return enter < exit;
    }
}

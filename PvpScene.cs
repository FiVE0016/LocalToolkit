namespace LocalToolkit;

// A named opponent can appear before either player may attack. Remaining in
// the ring or temporarily losing sight of that player must never select a dummy.
internal readonly record struct PvpDuel(uint Opponent, bool InArea, bool Ready)
{
    internal static uint ValidId(uint id, uint self) =>
        id is 0 or 0xE0000000 or uint.MaxValue || id == self ? 0 : id;

    internal bool BlocksPractice => InArea || Opponent != 0;
    internal bool CanFight => Opponent != 0 && Ready;
    internal bool Allows(uint entity) => !BlocksPractice || CanFight && entity == Opponent;
    internal bool AcceptsSubmission(ulong enemy, uint current) => CanFight && Opponent == current &&
        (enemy == 0 || enemy == Opponent);
}

// Apply scene defaults once. A manual pause survives death, loading the
// opponent again, animation lock and the rest of the same match.
internal sealed class PvpScene
{
    private uint territory;
    private bool enteredMatch;
    internal PvpDuel Duel { get; private set; }
    internal bool Started { get; private set; }

    internal void Reset()
    {
        territory = 0;
        enteredMatch = Started = false;
        Duel = default;
    }

    internal bool? Observe(uint zone, bool match, PvpDuel duel)
    {
        if (zone == 0) return null;
        var entered = territory != zone;
        if (entered) { Reset(); territory = zone; }
        if (zone != PvpTargetPolicy.Den)
        {
            if (!match || enteredMatch) return null;
            enteredMatch = true;
            return true;
        }

        var changed = Duel.Opponent != duel.Opponent;
        var stop = entered || changed || !Duel.BlocksPractice && duel.BlocksPractice;
        if (changed) Started = false;
        Duel = duel;
        if (!Started && duel.CanFight)
        {
            Started = true;
            return true;
        }
        return stop ? false : null;
    }
}

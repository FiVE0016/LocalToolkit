namespace LocalToolkit;

internal sealed class DutyStanceActivation
{
    private ulong player;
    private uint territory;
    private uint action;
    private long eligibleAt;
    private long nextAttempt;
    private bool activated;

    internal bool NeedsActivation(ulong playerId, uint territoryId, uint actionId, bool hasStance, long now)
    {
        if (player != playerId || territory != territoryId || action != actionId)
        {
            player = playerId;
            territory = territoryId;
            action = actionId;
            eligibleAt = now + 1_000;
            nextAttempt = 0;
            activated = false;
        }
        if (activated || now < eligibleAt)
            return false;
        activated = hasStance;
        return !activated && now >= nextAttempt;
    }

    internal void WaitForReply(long now) => nextAttempt = now + 2_000;

    internal void Reset()
    {
        player = 0;
        territory = action = 0;
        eligibleAt = nextAttempt = 0;
        activated = false;
    }
}

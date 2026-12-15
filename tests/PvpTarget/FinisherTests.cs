using LocalToolkit;

internal static class FinisherTests
{
    public static void Run()
    {
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Machinist finisher: " + label);
        }

        var stable = new PvpFinisherPolicy();
        stable.Sample(0, 1, 60000);
        Check(stable.CanFinish(0, 0, 1, 4), "low HP and votes alone cannot predict a death");
        foreach (var invalid in new[] { 0d, -1, double.NaN, double.PositiveInfinity, 40001 })
            Check(!stable.CanFinish(0, 0, invalid, 0), $"reject effective HP {invalid}");
        stable.Sample(1000, 38800, 60000);
        Check(stable.CanFinish(1000, 0, 38800, 0), "one possible regeneration tick to exactly 40000");
        stable.Sample(1100, 38801, 60000);
        Check(!stable.CanFinish(1100, 0, 38801, 0), "possible regeneration crosses the threshold");
        stable.Sample(1200, 40001, 60000);
        Check(!stable.CanFinish(1200, 0, 40001, 3), "the initial threshold always applies");
        stable.Sample(1300, 39900, 60000);
        Check(stable.CanFinish(1300, 0, 39900, 0), "a just-observed natural tick is not counted twice");

        var marginal = new PvpFinisherPolicy();
        marginal.Sample(0, 55000, 61500);
        marginal.Sample(250, 48500, 61500);
        marginal.Sample(700, 39500, 61500);
        Check(!marginal.CanFinish(700, 0, 39500, 1), "do not depend on allies to offset a possible heal");

        var healing = new PvpFinisherPolicy();
        healing.Sample(0, 14000, 60000);
        healing.Sample(100, 30000, 60000);
        Check(!healing.CanFinish(100, 0, 30000, 0), "recent large healing makes the finish uncertain");
        healing.Sample(600, 30000, 60000);
        healing.Sample(1100, 30000, 60000);
        Check(healing.CanFinish(1100, 0, 30000, 0), "recent healing loses weight with time");
        healing.Sample(1600, 30000, 60000);
        Check(healing.CanFinish(1600, 0, 30000, 0), "healing expires after the impact window");
        healing.Sample(1700, 37500, 60000);
        Check(!healing.CanFinish(1700, 0, 37500, 0), "new healing is observed");
        healing.Sample(2201, 37500, 60000);
        Check(healing.CanFinish(2201, 0, 37500, 0), "sampling gap clears stale healing");

        var focus = new PvpFinisherPolicy();
        focus.Sample(0, 50000, 60000);
        focus.Sample(100, 20000, 60000);
        Check(focus.CanFinish(100, 0, 20000, 2), "a single heavy hit is not sustained damage");
        focus.Sample(180, 16000, 60000);
        Check(focus.CanFinish(180, 0, 16000, 2), "packets in one burst are not separate waves");
        focus.Sample(500, 11000, 60000);
        Check(focus.CanFinish(500, 0, 11000, 0), "no ally confirmation preserves a solo finish");
        Check(!focus.CanFinish(500, 0, 11000, 1), "focused target projected dead before impact");
        focus.Sample(500, 11000, 60000);
        Check(!focus.CanFinish(500, 0, 11000, 1), "a second probe does not change the forecast");
        focus.Sample(1000, 11000, 60000);
        focus.Sample(1250, 11000, 60000);
        Check(!focus.CanFinish(1250, 0, 11000, 2), "hold through a short gap between waves");
        focus.Sample(1251, 11000, 60000);
        Check(focus.CanFinish(1251, 0, 11000, 2), "stale pressure cannot veto the shot");

        var protectedTarget = new PvpFinisherPolicy();
        protectedTarget.Sample(0, 30000, 60000);
        protectedTarget.Sample(100, 25000, 60000);
        protectedTarget.Sample(600, 20000, 60000);
        Check(!protectedTarget.CanFinish(600, 0, 20000, 2), "two sustained losses threaten an unshielded target");
        Check(protectedTarget.CanFinish(600, 10, 26000, 2), "a current shield can absorb the predicted damage");
        Check(!protectedTarget.CanFinish(600, 10, 40001, 2), "future allied damage cannot bypass the HP limit");
        protectedTarget.Sample(700, 20000, 65000);
        Check(protectedTarget.CanFinish(700, 0, 20000, 1), "changing max HP resets pressure");
        protectedTarget.Sample(800, 0, 65000);
        Check(!protectedTarget.CanFinish(800, 0, 1, 0), "dead targets stay ineligible");
        protectedTarget.Sample(900, 35000, 65000);
        Check(protectedTarget.CanFinish(900, 0, 35000, 1), "revival is not a recent heal");
        protectedTarget.Sample(950, 37000, 65000);
        protectedTarget.Sample(920, 37000, 65000);
        Check(protectedTarget.CanFinish(920, 0, 37000, 1), "time rollback discards old observations");
        protectedTarget.Sample(960, 65001, 65000);
        Check(!protectedTarget.CanFinish(960, 0, 20000, 1), "ignore impossible HP");
    }
}

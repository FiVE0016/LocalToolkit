using System.Numerics;
using Smn = LocalToolkit.PvpSummonerPolicy;
using War = LocalToolkit.PvpWarriorPolicy;

namespace LocalToolkit;

// Only the framework thread updates this ledger. Match delayed effects to a
// confirmed request, never treat a missing reply as a rejection or a hit.
internal sealed partial class PvpMatchStats
{
    internal sealed class Row
    {
        internal int Attempts, Confirmed, LocalRejects, ServerRejects, Hits;
        internal long Damage;
        internal int Unknown => Attempts - Confirmed - LocalRejects - ServerRejects;
    }

    // Each target has several effect slots. A source-side Inner Release identifies
    // the delayed packet even when no enemy received the Guard restriction.
    internal struct ScreamEffects
    {
        private uint targets;
        private bool release;
        internal readonly int? Count => release ? BitOperations.PopCount(targets) : null;

        internal void Observe(int target, byte type, ushort value, byte param4)
        {
            var source = (param4 & 0x80) != 0;
            if (source && type == 15 && value == War.Release) release = true;
            if (!source && type == 14 && value == 3021 && (uint)target < 32)
                targets |= 1u << target;
        }
    }

    internal readonly record struct Reply(long At, uint Action, uint Sequence, uint Error = 0,
        int Hits = 0, long Damage = 0, bool OwnedTurret = false, bool OwnedPet = false, int? ScreamTargets = null);
    private readonly record struct Request(long At, uint Action, uint Sequence, bool Execution = false);
    private readonly List<Request> open = [];
    private readonly Dictionary<uint, long> delayed = [];
    private readonly Dictionary<uint, Row> rows = [];
    internal IReadOnlyDictionary<uint, Row> Rows => rows;
    private long turretUntil, wildfireUntil;
    private const uint SheltronBurst = 29068;
    private long? sheltronConfirmedAt;
    private (long At, uint Sequence)? pendingScream;
    private int screamReplies, screamTargets;
    internal string ScreamText => rows.TryGetValue(War.Scream, out var row) && row.Confirmed > 0
        ? $"　怒号禁防 {screamTargets} 人次，效果回执 {screamReplies}/{row.Confirmed}" : "";
    private uint activeSummon;
    private long summonedAt;
    private Request? last;
    private long nextAuto, nextFastGuard;
    private readonly Dictionary<uint, long> nextFastSupplement = [];
    private uint latestSupplementSequence;
    private Reply? supplementRejection;
    internal long GuardReadyAt { get; private set; }

    // Read immediately after Receive. Only shorten our provisional hold.
    // The normal action, resource and status checks still run on the next poll.
    internal long SupplementReadyAt(uint action, long normalReadyAt) =>
        supplementRejection is { } reply && reply.Action == action
            ? Math.Min(normalReadyAt, reply.At + 500) : normalReadyAt;

    internal void Submit(long now, uint action, uint sequence, bool accepted)
    {
        supplementRejection = null;
        latestSupplementSequence = accepted && action is PvpAbilityPolicy.Recuperate or PvpAbilityPolicy.Purify
            ? sequence : 0;
        if (!rows.TryGetValue(action, out var row)) rows[action] = row = new();
        ++row.Attempts;
        if (!accepted)
        {
            ++row.LocalRejects;
            nextAuto = Math.Max(nextAuto, now + 300);
            return;
        }
        // Keep the normal poll interval once the actual effect arrives. Short
        // weaves can legitimately be confirmed in as little as 100 ms.
        var guard = action == PvpAbilityPolicy.Guard;
        nextAuto = now + (guard ? 1100 : 200);
        if (guard) GuardReadyAt = now + 1500;
        var request = new Request(now, action, sequence);
        last = request;
        open.RemoveAll(x => now - x.At > 5000);
        open.Add(request);
    }

    // Never hold manual inputs. The client can clear AnimationLock before the
    // server has answered, particularly when an action is rejected.
    internal bool Waiting(long now, uint handled)
    {
        if (now < nextAuto) return true;
        if (last is not { } pending) return false;
        if ((pending.Sequence == 0 || pending.Sequence != handled || now - pending.At < 450) &&
            now - pending.At < (pending.Action == PvpMachinistPolicy.Spite ? 2400 : 1100))
            return true;
        last = null;
        return false;
    }

    // Demi-Bahamut's Megaflare and Wyrmwave, or Demi-Phoenix's Scarlet Flame.
    // Exclude healing, periodic ticks and the player's own follow-up actions.
    internal static uint SummonFor(uint action) => action switch
    {
        29675 or 29676 => Smn.Bahamut,
        29681 => Smn.Phoenix,
        _ => 0,
    };

    internal bool Receive(Reply e)
    {
        supplementRejection = null;
        var id = e.Action;
        if (id == War.Scream)
        {
            if (e.OwnedPet || e.OwnedTurret) return false;
            if (e.Sequence == 0 && e.Error == 0)
            {
                // CN replays show a single effect about 1.2s after the numbered
                // confirmation. Keep control effects separate from damage hits.
                if (pendingScream is not { } pending || e.At - pending.At is < 500 or > 2500 ||
                    e.ScreamTargets is not int count || count is < 0 or > 32) return false;
                pendingScream = null;
                ++screamReplies;
                screamTargets += count;
                return true;
            }
        }
        if (id == SheltronBurst)
        {
            // The owner's shield expires once, about four seconds after confirmation.
            // Its separate effect packet contains all targets and has no source sequence.
            if (e.OwnedPet || e.OwnedTurret || e.Sequence != 0 || e.Error != 0 ||
                sheltronConfirmedAt is not long start || e.At - start is < 3500 or > 4500 ||
                e.Hits <= 0 || e.Damage <= 0) return false;
            sheltronConfirmedAt = null;
            id = PvpPaladinPolicy.Sheltron;
        }
        else if (e.OwnedPet)
        {
            id = SummonFor(id);
            if (id == 0 || id != activeSummon || e.Error != 0 || e.Sequence != 0 ||
                e.Hits <= 0 || e.Damage <= 0 || e.At < summonedAt || e.At - summonedAt > 20000) return false;
        }
        else if (e.Error != 0 || e.Sequence != 0)
        {
            if (id == PvpPaladinPolicy.Sheltron && e.OwnedTurret) return false;
            // Some server rejections carry sequence 0. Attribute only a single
            // recent request of the same action, never a previous use.
            var index = -1;
            for (var i = open.Count - 1; i >= 0; --i)
            {
                var r = open[i];
                if (r.Action != id || e.At < r.At || e.At - r.At > 5000) continue;
                if (e.Sequence == 0)
                {
                    if (e.At - r.At > 1000) continue;
                    if (index >= 0) return false;
                }
                else if (r.Sequence != e.Sequence) continue;
                index = i;
                if (e.Sequence != 0) break;
            }
            if (index < 0)
            {
                if (e.Error == 0)
                {
                    delayed.Remove(id);
                    if (id == 29412) turretUntil = 0;
                    if (id == 29409) wildfireUntil = 0;
                    if (id == PvpPaladinPolicy.Sheltron) sheltronConfirmedAt = null;
                    if (id == War.Scream && pendingScream?.Sequence != e.Sequence) pendingScream = null;
                    if (id is Smn.Bahamut or Smn.Phoenix) activeSummon = 0;
                }
                return false;
            }
            var request = open[index];
            open.RemoveAt(index);
            RecordExecutionReply(request, e);
            var current = last == request;
            if (current) last = null;
            var row = rows[id];
            if (e.Error != 0)
            {
                ++row.ServerRejects;
                // Guard can be rejected as crowd control ends. Only release
                // our own provisional delay on a timely, matched rejection.
                // Leave manual input, active Guard and the game cooldown alone.
                if (e.Error == 579 && id == PvpAbilityPolicy.Guard && current &&
                    e.At - request.At <= 1000 && e.At >= nextFastGuard)
                {
                    nextAuto = GuardReadyAt = e.At + 200;
                    nextFastGuard = e.At + 2000;
                }
                else if (e.Error == 579)
                {
                    nextAuto = Math.Max(nextAuto, e.At + 500);
                    // Only the newest numbered Purify or Recuperate request may
                    // release its own longer hold. Rate-limit each independently.
                    if (current && e.Sequence != 0 && e.Sequence == latestSupplementSequence &&
                        e.At - request.At <= 1000 && e.At >= nextFastSupplement.GetValueOrDefault(id))
                    {
                        supplementRejection = e;
                        nextFastSupplement[id] = e.At + 2000;
                    }
                }
                return true;
            }
            ++row.Confirmed;
            if (id == War.Scream)
            {
                pendingScream = (e.At, e.Sequence);
                return true;
            }
            if (id == PvpPaladinPolicy.Sheltron)
            {
                sheltronConfirmedAt = e.At;
                return true;
            }
            if (id == 29412) turretUntil = e.At + 12500;
            if (id == 29409) wildfireUntil = e.At + 10500;
            if (id is Smn.Bahamut or Smn.Phoenix)
            {
                activeSummon = id;
                summonedAt = e.At;
            }
            if (e.Damage == 0) delayed[id] = e.At + 3500;
            else delayed.Remove(id);
        }
        else if (id == 29413)
        {
            if (!e.OwnedTurret || turretUntil == 0 || e.At > turretUntil) return false;
            id = 29412;
        }
        else if (id is 29410 or 29411)
        {
            if (wildfireUntil == 0 || e.At > wildfireUntil) return false;
            id = 29409;
        }
        else if (!delayed.Remove(id, out var until) || e.At > until)
        {
            if (id is Smn.Bahamut or Smn.Phoenix) activeSummon = 0;
            return false;
        }
        // The ground cast confirms the summon. Its damage comes exclusively
        // from the owned pet effects above, never from the player's packet.
        if (!e.OwnedPet && id is Smn.Bahamut or Smn.Phoenix) return true;
        if (e.Damage > 0 && e.Hits > 0 && rows.TryGetValue(id, out var credit))
        {
            credit.Hits += e.Hits;
            credit.Damage += e.Damage;
        }
        return true;
    }
}

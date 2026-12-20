using System.Text;

namespace LocalToolkit;

// Separate from the automatic ledger. A matched, positive damage effect on
// a distinct target is required. Never infer Guard from low numbers alone.
internal sealed class PvpGuardHits
{
    private sealed class Request(long at, uint action, uint sequence, uint primary, bool manual)
    {
        internal readonly long At = at;
        internal readonly uint Action = action, Sequence = sequence, Primary = primary;
        internal readonly bool Manual = manual;
        internal readonly HashSet<uint> Targets = new();
    }

    internal sealed class Row
    {
        internal int Hits, Before, After, Uncertain, Splash;
        internal int Overlaps => Before + After + Uncertain;
    }

    private readonly List<Request> pending = new(32);
    private readonly Dictionary<uint, int> timings = new();
    internal readonly Dictionary<(uint Action, bool Manual), Row> Rows = new();
    internal bool HasHits => Rows.Count != 0;
    internal int ObservedMs(uint action) => timings.GetValueOrDefault(action);

    internal void Track(long now, uint action, uint seq, uint primary, bool manual)
    {
        if (now <= 0 || seq == 0 || !PvpGuardImpact.Valuable(action)) return;
        for (var i = pending.Count - 1; i >= 0; --i)
        {
            var old = pending[i];
            if (now - old.At > 6000) pending.RemoveAt(i);
            else if (old.Sequence == seq) return;
        }
        if (pending.Count >= 32) pending.RemoveAt(0);
        pending.Add(new(now, action, seq, primary, manual));
    }

    internal bool Resolve(long at, uint action, uint seq, uint error, ReadOnlySpan<uint> victims, PvpGuardWatch watch)
    {
        if (seq == 0 || !PvpGuardImpact.Valuable(action)) return false;
        for (var i = pending.Count - 1; i >= 0; --i)
        {
            var request = pending[i];
            if (request.Sequence != seq || request.Action != action || at - request.At is < 0 or > 6000) continue;
            if (error != 0) { pending.RemoveAt(i); return false; }
            var changed = false;
            foreach (var victim in victims)
            {
                if (victim is 0 or 0xE0000000 || !request.Targets.Add(victim)) continue;
                if (request.Targets.Count == 1)
                {
                    var delay = (int)(at - request.At);
                    var old = ObservedMs(action);
                    timings[action] = old == 0 ? delay : (old * 3 + delay) / 4;
                }
                var key = (action, request.Manual);
                if (!Rows.TryGetValue(key, out var row)) Rows[key] = row = new();
                row.Hits++;
                changed = true;
                switch (watch.AtHit(victim, request.At, at))
                {
                    case PvpGuardWatch.Overlap.Before: ++row.Before; break;
                    case PvpGuardWatch.Overlap.After: ++row.After; break;
                    case PvpGuardWatch.Overlap.Uncertain: ++row.Uncertain; break;
                    default: continue;
                }
                if (request.Primary != victim) ++row.Splash;
            }
            return changed;
        }
        return false;
    }

    internal string Describe(Func<uint, string> name)
    {
        if (!HasHits) return "";
        var text = new StringBuilder("高威力技能与防御（按正伤害目标人次估计）");
        foreach (var manual in new[] { false, true })
        {
            var rows = Rows.Where(pair => pair.Key.Manual == manual).OrderByDescending(pair => pair.Value.Overlaps).ToArray();
            if (rows.Length == 0) continue;
            text.AppendLine().Append(manual ? "手动/其他" : "自动")
                .Append($"　命中 {rows.Sum(p => p.Value.Hits)}　与防御重叠 {rows.Sum(p => p.Value.Overlaps)}");
            foreach (var ((id, _), r) in rows)
            {
                if (r.Overlaps == 0) continue;
                var skill = name(id) + (PvpMitigation.BypassesGuard(id) ? "（穿防）" : "");
                text.AppendLine().Append($"{skill}　出手前已开 {r.Before}　出手后才开 {r.After}　时序不明 {r.Uncertain}　其中范围波及 {r.Splash}");
            }
        }
        return text.AppendLine().Append("仅计技能和序号匹配的伤害回执。防御重叠不代表实际减伤。").ToString();
    }
}

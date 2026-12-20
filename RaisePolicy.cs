namespace LocalToolkit;

// Keep only the observed raise options. An edit is sticky even when it later agrees
// with the unified setting. Never infer an individual job from the current player.
public sealed record RaiseSetting(string Key, string Plugin, string Option, string Jobs, string Value)
{
    public string? Previous { get; init; }
}

internal static class RaisePolicy
{
    // 1.0.10.90 had only a "reserve" switch. Migrate enabled users to "do not use".
    // An old unchecked switch must not opt a player into new hotbar replacements.
    internal static bool? Preference(Configuration config) =>
        (config.ManageRaiseSwiftcast ?? config.ReserveRaiseSwiftcast) ? !config.ReserveRaiseSwiftcast : null;

    internal static bool ReserveWrath(Configuration config) =>
        Preference(config) == false && !(config.RaiseSettings != null &&
            config.RaiseSettings.TryGetValue("Wrath.Require", out var option) &&
            option is { Previous: not null, Value: "开启" });

    internal static bool Observe(Dictionary<string, RaiseSetting> saved, RaiseSetting[] current)
    {
        var changed = false;
        foreach (var item in current)
        {
            saved.TryGetValue(item.Key, out var old);
            var previous = old != null && old.Value != item.Value ? old.Value : old?.Previous;
            var next = item with { Previous = previous };
            if (old == next) continue;
            saved[item.Key] = next;
            changed = true;
        }
        // An unloaded plugin, another preset or an unavailable read is not a user edit.
        return changed;
    }

    internal static void Follow(Configuration config, string key)
    {
        if (config.RaiseSettings.TryGetValue(key, out var item))
            config.RaiseSettings[key] = item with { Previous = null };
    }
}

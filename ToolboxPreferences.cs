using Dalamud.Configuration;

namespace LocalToolkit;

public sealed class Configuration : IPluginConfiguration
{
    internal const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;
    public bool AutoHideOrderHotbar { get; set; }
    public bool AutoRetryRepositories { get; set; }
    public bool AutoFillPluginIcons { get; set; } = true;

    internal Configuration Copy() => (Configuration)MemberwiseClone();
}

internal sealed class ToolboxPreferences(Configuration? initial, Action<Configuration> save)
{
    private readonly object sync = new();
    private Configuration current = initial ?? new Configuration();

    internal Configuration Current => Volatile.Read(ref current);

    internal void Update(Action<Configuration> change)
    {
        lock (sync)
        {
            var next = current.Copy();
            next.Version = Math.Max(next.Version, Configuration.CurrentVersion);
            change(next);
            save(next);
            Volatile.Write(ref current, next);
        }
    }
}

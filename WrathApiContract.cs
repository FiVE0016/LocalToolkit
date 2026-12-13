using System.Reflection;
using Dalamud.Plugin;

namespace LocalToolkit;

// Obtain the API actually used by this provider. Other loaded plugins can carry different
// versions of WrathCombo.API, so resolving it by simple name in the AppDomain is ambiguous.
internal sealed record WrathApiContract(Assembly Plugin, Assembly Assembly)
{
    internal static bool TryGet(IDalamudPluginInterface pi, out WrathApiContract api)
    {
        api = null!;
        try
        {
            var plugin = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(candidate =>
                candidate.GetName().Name == "WrathCombo" &&
                pi.GetPlugin(candidate) is { IsLoaded: true, InternalName: "WrathCombo" });
            if (plugin == null || ForProvider(plugin) is not { } contract)
                return false;
            api = contract;
            return true;
        }
        catch (Exception) { return false; }
    }

    internal static WrathApiContract? ForProvider(Assembly plugin)
    {
        var provider = plugin.GetType("WrathCombo.Services.IPC.Provider");
        var result = provider?.GetMethod("SetAutoRotationConfigState", BindingFlags.Instance | BindingFlags.Public,
            [typeof(Guid), typeof(object), typeof(object)])?.ReturnType;
        return result is { IsEnum: true, FullName: "WrathCombo.API.Enum.SetResult" } &&
               result.Assembly.GetName().Name == "WrathCombo.API" ? new(plugin, result.Assembly) : null;
    }

    // The public read reflects both the user's preference and current temporary leases.
    // Do not acquire a lease, write a setting or invoke the synchronous IPCEnabled getter.
    internal Func<Enum?>? CreateModeReader(IDalamudPluginInterface pi)
    {
        var options = Assembly.GetType("WrathCombo.API.Enum.AutoRotationConfigOption");
        var modes = Assembly.GetType("WrathCombo.API.Enum.DPSRotationMode");
        if (options?.IsEnum != true || modes?.IsEnum != true ||
            !Enum.TryParse(options, "DPSRotationMode", out var key)) return null;
        var index = Convert.ToInt32(key);
        var read = pi.GetIpcSubscriber<object, object>("WrathCombo.GetAutoRotationConfigState");
        long retryAfter = 0;
        return () =>
        {
            var now = Environment.TickCount64;
            if (now < retryAfter) return null;
            try
            {
                if (read.HasFunction)
                {
                    var raw = read.InvokeFunc(index);
                    if (raw is Enum value && value.GetType() == modes) return value;
                    if (raw is int id) return (Enum)Enum.ToObject(modes, id);
                }
            }
            catch (Exception) { /* Use the verified read-only getter during a provider reload. */ }
            retryAfter = now + 2_000;
            return null;
        };
    }
}

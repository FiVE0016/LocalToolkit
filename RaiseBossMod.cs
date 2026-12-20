using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// Read saved presets through IPC, including inactive ones. Switching presets or holding
// a modifier must not look like an edit. Never write preset files or transient overrides.
internal sealed partial class RaiseBossMod(IDalamudPluginInterface pi, IPluginLog log) : IDisposable
{
    private const string Healer = "BossMod.Autorotation.xan.HealerAI";
    private const string Caster = "BossMod.Autorotation.xan.Caster";
    private const string Owner = "local.localtoolkit.boss-raise";
    private static RaiseBossMod? active;
    private Assembly? boss, rotations;
    private readonly List<TargetHarmonyPatch> installed = [];
    private long retryAt;
    private bool disposed;
    internal string Status { get; private set; } = "等待 BossMod";

    private sealed record Control(bool Prefer, IReadOnlySet<string> Exceptions);
    private Control? control;
    private sealed record Scope(string? Key);
    private readonly ConditionalWeakTable<object, Scope> scopes = new();

    private static string Key(string name, string type) =>
        "Boss." + (type == Healer ? "Healer." : "Caster.") +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)).AsSpan(0, 16));

    private static IEnumerable<RaiseSetting> Read(string name, string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("Name").GetString() != name) yield break;
        foreach (var module in root.GetProperty("Modules").EnumerateObject())
        {
            if (module.Name is not (Healer or Caster)) continue;
            var healer = module.Name == Healer;
            string standard = "关闭";
            List<string>? modifiers = null;
            foreach (var row in module.Value.EnumerateArray())
            {
                if (row.GetProperty("Track").GetString() != "Raise") continue;
                var option = row.GetProperty("Option").GetString() switch
                {
                    "None" => "关闭",
                    "Slowcast" => "优先即刻，可读条",
                    "Swiftcast" => "仅即刻",
                    "Hardcast" when healer => "不用即刻",
                    _ => throw new InvalidDataException("未知的 BossMod 复活策略。"),
                };
                if (row.TryGetProperty("Mod", out var mask) && mask.GetString() is { Length: > 0 } mod && mod != "None")
                    (modifiers ??= []).Add(mod + " " + option);
                else standard = option;
            }
            // BossMod removes the default None row when the user turns Raise off.
            if (modifiers != null) standard += " · " + string.Join(" · ", modifiers);
            yield return new RaiseSetting(Key(name, module.Name), "BossMod",
                name + (healer ? " · 治疗复活" : " · 法系复活"),
                healer ? "白魔、学者、占星、贤者、幻术师" : "召唤、赤魔、秘术师", standard);
        }
    }

    internal RaiseSetting[] Poll()
    {
        if (disposed || Environment.TickCount64 < retryAt) return [];
        try
        {
            if (boss == null || pi.GetPlugin(boss) is not { IsLoaded: true, InternalName: "BossMod" })
            {
                Detach();
                var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                var main = assemblies.FirstOrDefault(a => !a.IsDynamic && a.GetName().Name == "BossMod" &&
                    pi.GetPlugin(a) is { IsLoaded: true, InternalName: "BossMod" });
                if (main == null) { Status = "等待 BossMod"; return []; }
                var plugin = assemblies.FirstOrDefault(a => !a.IsDynamic && a.GetName().Name == "BossMod.Autorotation" &&
                    a.GetType(Healer)?.GetField("Manager")?.FieldType.Assembly == main);
                if (plugin == null) { Status = "等待 BossMod 循环模块"; return []; }
                if (!Supports(main, plugin))
                {
                    Status = "BossMod 版本未适配，保留原设置";
                    retryAt = Environment.TickCount64 + 30_000;
                    return [];
                }
                boss = main;
                rotations = plugin;
            }
            var list = pi.GetIpcSubscriber<List<string>>("BossMod.Presets.ListAll").InvokeFunc();
            var get = pi.GetIpcSubscriber<string, string?>("BossMod.Presets.Get");
            var settings = new List<RaiseSetting>();
            foreach (var name in list.Distinct(StringComparer.Ordinal))
                if (!string.IsNullOrEmpty(name) && get.InvokeFunc(name) is { Length: > 0 } json)
                    settings.AddRange(Read(name, json));
            Status = $"BossMod 已读取 {settings.Count} 项复活设置";
            return [.. settings];
        }
        catch (Exception error)
        {
            Failed(error);
            return [];
        }
    }

    internal void Apply(bool? prefer, IReadOnlySet<string> exceptions)
    {
        if (prefer == null)
        {
            Detach();
            retryAt = 0;
            Status = "BossMod 沿用原设置";
            return;
        }
        if (disposed || rotations == null || boss == null) return;
        try
        {
            if (installed.Count == 0) Install(rotations);
            Volatile.Write(ref control, new(prefer.Value, new HashSet<string>(exceptions, StringComparer.Ordinal)));
            Volatile.Write(ref active, this);
            Status = "BossMod 已接入";
        }
        catch (Exception error) { Failed(error); }
    }

    private void Failed(Exception error)
    {
        Detach();
        retryAt = Environment.TickCount64 + 30_000;
        Status = "BossMod 暂时保留原设置";
        log.Warning("[复活] BossMod 复活联动暂停。{Type}", error.GetBaseException().GetType().Name);
    }

    // Each active module is built anew by RotationModuleManager when its presets change.
    // Resolve the owning preset by module identity once, never by active-list order alone.
    private static Scope ResolveScope(object module)
    {
        var type = module.GetType();
        if (type.FullName is not (Healer or Caster)) return new(null);
        var manager = type.GetField("Manager")!.GetValue(module)!;
        var source = manager.GetType();
        if (source.GetField("Presets")!.GetValue(manager) is not IList { Count: > 0 } presets ||
            source.GetField("_activeModules", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(manager)
                is not IEnumerable modules) return new(null);
        foreach (ITuple entry in modules)
        {
            var item = entry[1]!;
            if (!ReferenceEquals(item.GetType().GetProperty("Module")!.GetValue(item), module)) continue;
            if (entry[0] is int index && (uint)index < (uint)presets.Count && presets[index] is { } preset &&
                preset.GetType().GetField("Name")!.GetValue(preset) is string { Length: > 0 } name)
                return new(Key(name, type.FullName));
        }
        return new(null);
    }

    private static int SelectMode(int original, object module, bool healerHasInstant)
    {
        if (original == 0) return 0;
        var owner = Volatile.Read(ref active);
        if (owner == null || Volatile.Read(ref owner.control) is not { } policy) return original;
        try
        {
            var key = owner.scopes.GetValue(module, ResolveScope).Key;
            if (key == null || policy.Exceptions.Contains(key)) return original;
            if (policy.Prefer) return 2;
            // Native HealerAI.Hardcast waits until an existing Swiftcast wears off.
            // Its Swiftcast branch goes straight to Raise when the buff covers this GCD.
            return healerHasInstant ? 1 : 3;
        }
        catch { return original; }
    }

    private void Detach()
    {
        Interlocked.CompareExchange(ref active, null, this);
        Volatile.Write(ref control, null);
        foreach (var patch in installed)
        {
            try { patch.Remove(); }
            catch (Exception e) { log.Warning("[复活] 无法移除 BossMod 回调。{Type}", e.GetType().Name); }
        }
        installed.Clear();
        scopes.Clear();
        boss = rotations = null;
    }

    public void Dispose()
    {
        disposed = true;
        Detach();
    }
}

using System.Reflection;
using Dalamud.Game.ClientState.Objects.Types;

namespace LocalToolkit;

// Bind once per supported Wrath load. Do not leave our candidate in the
// hotbar cache, which is keyed by button ID and does not include the enemy.
internal sealed class PvpWrathResolver
{
    private readonly Func<bool> replacing;
    private readonly Func<bool> singleTargetEnabled;
    private readonly FieldInfo filtered;
    internal Func<IGameObject, bool> InSight { get; }
    private Func<bool> OrogenyEnabled { get; init; } = static () => false;
    internal bool AllowsOrogeny => OrogenyEnabled();
    internal Func<bool> WarriorEnabled { get; private init; } = static () => false;
    internal Func<PvpWarriorPolicy.Options> WarriorOptions { get; private init; } = static () => default;
    internal Func<bool> MountainEnabled { get; private init; } = static () => false;
    internal Func<bool> SlipstreamEnabled { get; private init; } = static () => false;
    internal Func<bool> PaladinEnabled { get; private init; } = static () => false;
    internal Func<bool> RampartEnabled { get; private init; } = static () => false;
    internal Func<bool> SheltronEnabled { get; private init; } = static () => false;
    internal Func<PvpPaladinPolicy.Options> PaladinOptions { get; private init; } = static () => default;
    private Func<Dictionary<string, int>>? CustomInts { get; init; }
    internal int HolyThreshold => CustomInts?.Invoke()?.GetValueOrDefault("PLDPvP_HolySpirit_Threshold", 0) ?? -1;
    internal int RampartThreshold => CustomInts?.Invoke()?.GetValueOrDefault("PLDPvP_RampartThreshold", 0) ?? -1;
    private readonly PvpRecommendation<IGameObject> recommendation;

    private PvpWrathResolver(Func<bool> replacing, Func<bool> singleTargetEnabled,
        FieldInfo filtered, Func<IGameObject, bool> inSight, PvpRecommendation<IGameObject> recommendation)
    {
        this.replacing = replacing;
        this.singleTargetEnabled = singleTargetEnabled;
        this.filtered = filtered;
        InSight = inSight;
        this.recommendation = recommendation;
    }

    internal bool Ready => replacing() && singleTargetEnabled() && filtered.GetValue(null) != null;
    internal Func<uint, bool> IsPve { set => recommendation.IsPve = value; }
    internal uint Recommend(IBattleChara enemy) => recommendation.For(enemy);
    internal uint Recommend(IBattleChara enemy, out PvpRecommendationIssue issue) => recommendation.For(enemy, out issue);

    internal static PvpWrathResolver Bind(Assembly assembly, object replacer)
    {
        if (assembly.GetName() is not { Name: "WrathCombo", Version: { } v } || v != new Version(1, 0, 4, 29))
            throw new NotSupportedException("仅适配 WrathCombo 1.0.4.29。");
        var type = assembly.GetType("WrathCombo.Core.ActionReplacer", true)!;
        if (replacer.GetType() != type) throw new ArgumentException(nameof(replacer));
        var functions = assembly.GetType("WrathCombo.CustomComboNS.Functions.CustomComboFunctions", true)!;
        var target = functions.GetProperty("OverrideTarget", BindingFlags.Public | BindingFlags.Static)!;
        var current = functions.GetProperty("CurrentTarget", BindingFlags.Public | BindingFlags.Static)!.GetMethod!;
        var sight = functions.GetMethod("IsInLineOfSight", BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(IGameObject)])!;
        var replacing = type.GetProperty("ActionReplacingEnabled")!.GetMethod!;
        var filtered = type.GetField("FilteredCombos", BindingFlags.Public | BindingFlags.Static)!;
        var enabled = assembly.GetType("WrathCombo.Native.CustomActionHelper", true)!
            .GetMethod("CustomActionEnabled", BindingFlags.Public | BindingFlags.Static)!;
        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        var recommend = type.GetMethod("GetAdjustedAction", instance, [typeof(uint)])!;
        var native = type.GetMethod("OriginalHook", instance, [typeof(uint)])!;
        if (filtered == null || !PluginCompatibility.MatchesMethods(assembly, target.GetMethod!, target.SetMethod!,
                current, enabled, replacing, recommend, native, sight))
            throw new NotSupportedException("WrathCombo 单体推荐或临时目标接口已变化。");

        object?[] args = [Enum.Parse(enabled.GetParameters().Single().ParameterType, "SingleTargetDPS")];
        var smite = BindPreset(assembly, functions, "PLDPvP_ShieldSmite");
        var imperator = BindPreset(assembly, functions, "PLDPvP_Imperator");
        var confiteor = BindPreset(assembly, functions, "PLDPvP_Confiteor");
        var holy = BindPreset(assembly, functions, "PLDPvP_HolySpirit");
        var blades = BindPreset(assembly, functions, "PLDPvP_PhalanxCombo");
        var chaos = BindPreset(assembly, functions, "WARPvP_BurstMode_InnerChaos");
        var rend = BindPreset(assembly, functions, "WARPvP_BurstMode_PrimalRend");
        var blood = BindPreset(assembly, functions, "WARPvP_BurstMode_Bloodwhetting");
        var scream = BindPreset(assembly, functions, "WARPvP_BurstMode_PrimalScream");
        var blota = BindPreset(assembly, functions, "WARPvP_BurstMode_Blota");
        // Wrath's GetCustomIntValue may write defaults. Read only the
        // verified dictionary getter and never create or change a setting.
        var ints = assembly.GetType("WrathCombo.Core.Configuration")?
            .GetProperty("CustomIntValues", BindingFlags.NonPublic | BindingFlags.Static)?.GetMethod;
        return new(replacing.CreateDelegate<Func<bool>>(replacer), () => enabled.Invoke(null, args) is true,
            filtered, sight.CreateDelegate<Func<IGameObject, bool>>(), new(target.GetMethod!.CreateDelegate<Func<IGameObject?>>(),
                target.SetMethod!.CreateDelegate<Action<IGameObject?>>(),
                current.CreateDelegate<Func<IBattleChara?>>(), static obj => obj.GameObjectId,
                recommend.CreateDelegate<Func<uint, uint>>(replacer), native.CreateDelegate<Func<uint, uint>>(replacer)))
        {
            OrogenyEnabled = BindPreset(assembly, functions, "WARPvP_BurstMode_Orogeny"),
            WarriorEnabled = BindPreset(assembly, functions, "WARPvP_BurstMode"),
            WarriorOptions = () => new(chaos(), rend(), blood(), scream(), blota()),
            MountainEnabled = BindPreset(assembly, functions, "SMNPvP_BurstMode_MountainBuster"),
            SlipstreamEnabled = BindPreset(assembly, functions, "SMNPvP_BurstMode_Slipstream"),
            PaladinEnabled = BindPreset(assembly, functions, "PLDPvP_Burst"),
            RampartEnabled = BindPreset(assembly, functions, "PLDPvP_Rampart"),
            SheltronEnabled = BindPreset(assembly, functions, "PLDPvP_Sheltron"),
            PaladinOptions = () => new(smite(), imperator(), confiteor(), holy(), blades()),
            CustomInts = ints?.ReturnType == typeof(Dictionary<string, int>) && PluginCompatibility.MatchesMethods(assembly, ints)
                ? ints.CreateDelegate<Func<Dictionary<string, int>>>() : null,
        };
    }

    // If a preset is unavailable, leave the corresponding extra action off.
    private static Func<bool> BindPreset(Assembly assembly, Type functions, string name)
    {
        var preset = assembly.GetType("WrathCombo.Combos.Preset");
        if (preset is not { IsEnum: true } ||
            !Enum.TryParse(preset, name, out var value) ||
            functions.GetMethod("IsEnabled", BindingFlags.Public | BindingFlags.Static, [preset]) is not { } check ||
            !PluginCompatibility.MatchesMethods(assembly, check)) return static () => false;
        object?[] args = [value];
        return () => check.Invoke(null, args) is true;
    }
}

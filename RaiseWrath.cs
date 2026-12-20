using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// Never set ALL_Caster_Raise through /wrath set. Wrath would switch off the user's
// RDM/SMN reverse bindings (Swiftcast -> Raise). Adjust only the forward button result.
internal sealed class RaiseWrath(IDalamudPluginInterface pi, IPluginLog log) : IDisposable
{
    private const string Healer = "Wrath.Healer", Caster = "Wrath.Caster";
    private const uint Swiftcast = 7561;
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static readonly Guid Supported = new("484f5386-49db-45ed-99d9-5f49b28999f9");
    private static RaiseWrath? active;
    [ThreadStatic] private static bool automatic;
    [ThreadStatic] private static bool resolving;
    [ThreadStatic] private static bool normalizing;
    private Binding? binding;
    private TargetHarmonyPatch? bossQueue;
    private bool? healer, caster;
    private long nextWarning, retryAt, retryBossAt;
    private bool disposed;

    internal string Status { get; private set; } = "等待 WrathCombo。";

    internal RaiseSetting[] Poll()
    {
        if (disposed || Environment.TickCount64 < retryAt) return [];
        try
        {
            if (binding != null && pi.GetPlugin(binding.Assembly) is not { IsLoaded: true })
                Release();
            if (binding == null)
            {
                if (!WrathApiContract.TryGet(pi, out var api))
                {
                    Status = "未加载 WrathCombo。";
                    return [];
                }
                binding = new Binding(api.Plugin);
            }
            var result = binding.Read();
            Status = binding.Enabled ? "WrathCombo 复活键已接入。" : "WrathCombo 已关闭技能替换，复活键沿用游戏设置。";
            RefreshBossScope();
            return result;
        }
        catch (Exception error)
        {
            Release();
            retryAt = Environment.TickCount64 + 10000;
            Status = "暂时无法读取 WrathCombo 复活设置，保留原规则。";
            Warn(error);
            return [];
        }
    }

    internal void Apply(bool? prefer, IReadOnlySet<string> exceptions)
    {
        if (disposed || !prefer.HasValue)
        {
            Release();
            retryAt = 0;
            Status = "WrathCombo 沿用原设置。";
            return;
        }
        if (binding == null) return;
        healer = exceptions.Contains(Healer) ? null : prefer;
        caster = exceptions.Contains(Caster) ? null : prefer;
        try
        {
            // Keep the automatic scope even when both manual buttons are exceptions.
            // RezParty and the toolkit's alliance checks both run under Run().
            if (!binding.Scope.Installed) binding.Scope.InstallScoped(Callback(nameof(EndAuto)));
            if (!binding.Button.Installed) binding.Button.InstallPostfix();
            Volatile.Write(ref active, this);
        }
        catch (Exception error)
        {
            Release();
            retryAt = Environment.TickCount64 + 10000;
            Status = "WrathCombo 复活键接入失败，保留原规则。";
            Warn(error);
        }
    }

    private void Release()
    {
        Interlocked.CompareExchange(ref active, null, this);
        try { bossQueue?.Remove(); } catch (Exception error) { Warn(error); }
        bossQueue = null;
        retryBossAt = 0;
        var old = binding;
        binding = null;
        if (old == null) return;
        try { old.Button.Remove(); } catch (Exception error) { Warn(error); }
        try { old.Scope.Remove(); } catch (Exception error) { Warn(error); }
    }

    private void Warn(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning) return;
        nextWarning = now + 30000;
        try { log.Warning("[复活键] WrathCombo 接口不可用。{Error}", DiagnosticPrivacy.Error(error)); }
        catch (Exception) { }
    }

    public void Dispose()
    {
        disposed = true;
        Release();
    }

    private static MethodInfo Callback(string name) => typeof(RaiseWrath).GetMethod(name, Static)!;
    private static void BeginAuto(out bool __state) { __state = automatic; automatic = true; }
    private static void EndAuto(bool __state) => automatic = __state;

    private static string? Key(uint job, uint spell) => (job, spell) switch
    {
        (6 or 24, 125) or (28, 173) or (33, 3603) or (40, 24287) => Healer,
        (27, 173) or (35, 7523) or (36, 18317) => Caster,
        _ => null,
    };

    private static uint Resolve(uint spell, uint original, bool? prefer, bool auto, bool instant, bool ready)
    {
        // Only undo known forward substitutions. Never override a blocked/custom action.
        if (auto && original is Swiftcast or 7430 or 7514) return spell;
        if (auto || prefer == null || (original != spell && original != Swiftcast)) return original;
        return prefer.Value && !instant && ready ? Swiftcast : spell;
    }

    // Only identify the caller on actual queue normalization of a raise candidate.
    // Ordinary hotbar refreshes must never inspect a stack or touch the BossMod queue.
    private void RefreshBossScope()
    {
        if (bossQueue?.Installed == true && pi.GetPlugin(bossQueue.Assembly) is { IsLoaded: true }) return;
        if (Environment.TickCount64 < retryBossAt)
        {
            Status += " BossMod 自动队列未接入。";
            return;
        }
        try { bossQueue?.Remove(); } catch (Exception error) { Warn(error); }
        bossQueue = null;
        var boss = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a =>
            !a.IsDynamic && a.GetName().Name == "BossMod" && pi.GetPlugin(a) is { IsLoaded: true, InternalName: "BossMod" });
        if (boss == null) return;
        try
        {
            if (!BossModRotationBuild.SupportsMain(boss))
                throw new NotSupportedException("未验证的 BossMod 复活队列。");
            var action = boss.GetType("BossMod.ActionID", true)!;
            var method = boss.GetType("BossMod.ActionManagerEx", true)!
                .GetMethod("NormalizeActionForQueue", Instance, [action])!;
            var patch = new TargetHarmonyPatch(method, Callback(nameof(BeginQueue)), "local.localtoolkit.wrath-raise-queue");
            patch.InstallScoped(Callback(nameof(EndQueue)));
            bossQueue = patch;
        }
        catch (Exception error)
        {
            Status += " BossMod 自动队列未接入。";
            retryBossAt = Environment.TickCount64 + 30000;
            Warn(error);
        }
    }

    private static void BeginQueue(out bool __state) { __state = normalizing; normalizing = true; }
    private static void EndQueue(bool __state) => normalizing = __state;

    // NormalizeActionForQueue is shared by UseActionDetour (manual) and UpdateDetour (auto).
    private static bool BossQueue()
    {
        foreach (var frame in new StackTrace(false).GetFrames())
            if (frame.GetMethod() is { Name: "UpdateDetour", DeclaringType.FullName: "BossMod.ActionManagerEx" })
                return true;
        return false;
    }

    // Run after Wrath's throttle cache, never write to LastActionInvokeFor. A cached
    // manual recommendation may be read a second time by an automatic cast in this frame.
    private static void Adjust(object __instance, uint __1, ref uint __result)
    {
        if (__1 is not (125 or 173 or 3603 or 24287 or 7523 or 18317) || resolving) return;
        var owner = Volatile.Read(ref active);
        if (owner?.binding is not { Enabled: true } current || !ReferenceEquals(current.Replacer, __instance)) return;
        try
        {
            resolving = true;
            if (current.InPvP() || current.Player() is not { IsDead: false } player) return;
            var job = player.ClassJob.RowId;
            if (Key(job, __1) is not { } key) return;
            var prefer = key == Healer ? owner.healer : owner.caster;
            if (automatic)
            {
                __result = Resolve(__1, __result, prefer, true, false, false);
                return;
            }
            if (prefer == null && __result == __1) return;
            var instant = false;
            var ready = false;
            if (prefer == true && (__result == __1 || __result == Swiftcast))
            {
                if (current.ClassLocked() || current.Disabled(job) || !current.Learned(__1) ||
                    (__1 == 18317 && !current.ActiveSpell(__1))) return;
                // A separate plugin can change the reported cast duration to zero.
                // Use the actual Swiftcast and Dualcast statuses instead.
                foreach (var status in player.StatusList)
                    if (status.StatusId is 167 or 1249) { instant = true; break; }
                ready = !instant && current.Ready(Swiftcast, false, false);
            }
            var result = Resolve(__1, __result, prefer, false, instant, ready);
            if (normalizing && result is (Swiftcast or 7430 or 7514) && BossQueue()) result = __1;
            __result = result;
        }
        catch (Exception error) { owner.Warn(error); }
        finally { resolving = false; }
    }

    private sealed class Binding
    {
        private const string Owner = "local.localtoolkit.wrath-raise-button";
        private readonly PropertyInfo config, actions, rotation, replacer;
        private readonly FieldInfo settings, require, changing, disabled;
        private readonly MethodInfo contains;
        private readonly object healer, caster;
        internal readonly Assembly Assembly;
        internal readonly TargetHarmonyPatch Scope, Button;
        internal readonly Func<IPlayerCharacter?> Player;
        internal readonly Func<bool> InPvP, ClassLocked;
        internal readonly Func<uint, bool> ActiveSpell, Learned;
        internal readonly Func<uint, bool, bool, bool> Ready;
        internal object? Replacer { get; private set; }
        internal bool Enabled { get; private set; }

        internal Binding(Assembly assembly)
        {
            if (assembly.GetName() is not { Name: "WrathCombo", Version: { } v } ||
                v != new Version(1, 0, 4, 29) || assembly.ManifestModule.ModuleVersionId != Supported)
                throw new NotSupportedException("未验证的 WrathCombo 复活键接口。");
            Assembly = assembly;
            var service = assembly.GetType("WrathCombo.Services.Service", true)!;
            config = service.GetProperty("Configuration", Static)!;
            actions = config.PropertyType.GetProperty("EnabledActions", Instance)!;
            var preset = assembly.GetType("WrathCombo.Combos.Preset", true)!;
            contains = actions.PropertyType.GetMethod("Contains", Instance, [preset])!;
            healer = Enum.Parse(preset, "ALL_Healer_Raise");
            caster = Enum.Parse(preset, "ALL_Caster_Raise");
            rotation = config.PropertyType.GetProperty("RotationConfig", Instance)!;
            settings = rotation.PropertyType.GetField("HealerSettings", Instance)!;
            require = settings.FieldType.GetField("AutoRezRequireSwift", Instance)!;
            changing = config.PropertyType.GetField("ActionChanging", Instance)!;
            disabled = assembly.GetType("WrathCombo.WrathCombo", true)!.GetField("DisabledJobsPVE", Static)!;
            replacer = service.GetProperty("ActionReplacer", Static)!;
            var functions = assembly.GetType("WrathCombo.CustomComboNS.Functions.CustomComboFunctions", true)!;
            Player = functions.GetProperty("LocalPlayer", Static)!.GetMethod!.CreateDelegate<Func<IPlayerCharacter?>>();
            InPvP = functions.GetMethod("InPvP", Static, Type.EmptyTypes)!.CreateDelegate<Func<bool>>();
            ActiveSpell = functions.GetMethod("IsSpellActive", Static, [typeof(uint)])!.CreateDelegate<Func<uint, bool>>();
            Learned = functions.GetMethod("ActionLearned", Static, [typeof(uint)])!.CreateDelegate<Func<uint, bool>>();
            Ready = functions.GetMethod("ActionReady", Static, [typeof(uint), typeof(bool), typeof(bool)])!
                .CreateDelegate<Func<uint, bool, bool, bool>>();
            ClassLocked = replacer.PropertyType.GetMethod("ClassLocked", Static, Type.EmptyTypes)!.CreateDelegate<Func<bool>>();
            var controller = assembly.GetType("WrathCombo.AutoRotation.AutoRotationController", true)!;
            Scope = new(controller.GetMethod("Run", Static, Type.EmptyTypes)!, Callback(nameof(BeginAuto)), Owner);
            Button = new(replacer.PropertyType.GetMethod("GetAdjustedActionDetour", Instance)!, Callback(nameof(Adjust)), Owner);
        }

        internal bool Disabled(uint job) => disabled.GetValue(null) is IList { Count: > 0 } list &&
            list.Contains(Enum.ToObject(disabled.FieldType.GetGenericArguments()[0], job));

        internal RaiseSetting[] Read()
        {
            var current = config.GetValue(null) ?? throw new InvalidOperationException();
            Replacer = replacer.GetValue(null) ?? throw new InvalidOperationException();
            Enabled = changing.GetValue(current) is true;
            return ReadRaw(actions.GetValue(current)!, settings.GetValue(rotation.GetValue(current))!);
        }

        // Read the live user settings, not PresetRuntimeStates or GetComboState:
        // a temporary IPC lease is not a persistent edit made by the user.
        private RaiseSetting[] ReadRaw(object enabled, object heal)
        {
            static string Value(bool value) => value ? "开启" : "关闭";
            return [
                new(Healer, "WrathCombo", "PvE → 通用 → 治疗职业：复活功能（100010）", "幻术、白魔、学者、占星、贤者",
                    Value(contains.Invoke(enabled, [healer]) is true)),
                new(Caster, "WrathCombo", "PvE → 通用 → 远程魔法职业：复活功能（100021）", "召唤、赤魔、青魔",
                    Value(contains.Invoke(enabled, [caster]) is true)),
                new("Wrath.Require", "WrathCombo", "自动循环 → 治疗设置 → 自动复活 → 需要 即刻咏唱/连续咏唱",
                    "幻术、白魔、学者、占星、贤者、召唤、赤魔、青魔", Value(require.GetValue(heal) is true)),
            ];
        }
    }
}

using System.Reflection;
using System.Runtime.CompilerServices;

internal static class BossAiTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    internal static void Run(Assembly boss, Assembly rotations, Assembly toolkit, Action<bool, string> check)
    {
        var adapter = toolkit.GetType("LocalToolkit.BossTargetPriorityAdapter", true)!;
        var supports = adapter.GetMethod("Supports", Static)!.CreateDelegate<Func<Assembly, bool>>();
        check(supports(boss), "BossMod target executor supported");
        var find = adapter.GetMethod("FindAutoTarget", Static)!.CreateDelegate<Func<Assembly, Assembly, MethodInfo?>>();
        var execute = find(boss, rotations);
        check(execute is { Name: "Execute", IsPublic: true, IsStatic: false } &&
            execute.DeclaringType == rotations.GetType("BossMod.Autorotation.MiscAI.AutoTarget", true) &&
            execute.ReturnType == typeof(void) &&
            execute.GetParameters().Select(p => p.ParameterType).SequenceEqual([
                boss.GetType("BossMod.Autorotation.StrategyValues", true)!,
                boss.GetType("BossMod.Actor", true)!.MakeByRefType(), typeof(float), typeof(bool)]),
            "BossMod AutoTarget.Execute signature");
        check(find(toolkit, rotations) == null, "reject mismatched BossMod assembly");
        check(find(boss, toolkit) == null, "reject missing AutoTarget module");

        var window = boss.GetType("BossMod.AI.AIWindow", true)!;
        var service = boss.GetType("BossMod.Service", true)!;
        check(service.GetField("WindowSystem", BindingFlags.Public | BindingFlags.Static)?.FieldType.FullName ==
            "Dalamud.Interface.Windowing.IWindowSystem", "BossMod window system");
        const BindingFlags privateField = BindingFlags.Instance | BindingFlags.NonPublic;
        var config = window.GetField("_config", privateField)?.FieldType;
        check(window.GetField("_masterSlot", privateField)?.FieldType == typeof(int), "AIWindow master slot");
        check(config == boss.GetType("BossMod.AI.AIConfig", true) &&
            config?.GetField("Enabled", BindingFlags.Public | BindingFlags.Instance)?.FieldType == typeof(bool),
            "AIWindow config enabled");
        check(window.GetMethod("DrawConditions", Instance, Type.EmptyTypes) is { IsPublic: true } draw &&
            draw.DeclaringType == window && draw.ReturnType == typeof(bool), "AIWindow.DrawConditions signature");

        var follow = toolkit.GetType("LocalToolkit.BossLoginFollow", true)!.GetMethod("ShouldFollow", Static)!
            .CreateDelegate<Func<int, bool, bool, bool>>();
        check(follow(-1, false, true), "fresh login can start follow");
        check(!follow(-1, false, false), "reload respects disabled AI");
        check(follow(-1, true, false), "reload can restore active AI");
        check(follow(-1, true, true), "login with enabled AI and no master");
        foreach (var slot in new[] { -2, 0, 1, 7 })
            check(!follow(slot, true, true) && !follow(slot, true, false) && !follow(slot, false, true),
                $"leave existing or unexpected slot {slot} untouched");

        // Model patch readiness only. No Harmony patches, native target reads or game services.
        var clear = adapter.GetMethod("AllowHardTargetClear", Static)!.CreateDelegate<Func<bool, bool>>();
        var auto = adapter.GetMethod("AllowAutoTarget", Static)!.CreateDelegate<Func<bool>>();
        void Expect(bool allowClear, bool allowAuto, string state)
        {
            check(!clear(false) && clear(true) == allowClear, state + " / hard target clear");
            check(auto() == allowAuto, state + " / auto-target");
        }

        using (var instance = (IDisposable)RuntimeHelpers.GetUninitializedObject(adapter))
        {
            var installed = adapter.GetField("patchInstalled", Instance)!;
            var setPve = adapter.GetMethod("SetSuppression", Instance)!.CreateDelegate<Action<bool>>(instance);
            var setPvp = adapter.GetMethod("SetPvpSuppression", Instance)!.CreateDelegate<Action<bool>>(instance);
            var release = adapter.GetMethod("Release", Instance)!.CreateDelegate<Action>(instance);
            Expect(true, true, "initial");
            setPve(true);
            Expect(true, true, "manual priority without patch");
            setPvp(true);
            Expect(false, false, "PvP before patch ready");
            installed.SetValue(instance, true);
            release();
            Expect(false, false, "manual priority released inside PvP");
            setPvp(false);
            Expect(true, true, "exit PvP without manual priority");
            setPve(true);
            Expect(false, true, "manual priority alone");
            setPvp(true);
            Expect(false, false, "both active");
            setPvp(false);
            Expect(false, true, "exit PvP preserves manual priority");
            setPvp(true);
        }
        Expect(true, true, "unload during PvP");
    }
}

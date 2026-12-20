using System.Collections;
using System.Reflection;

namespace LocalToolkit;

internal sealed partial class WrathTankTargetAdapter
{
    private static bool TryAllianceHeal(bool canHeal, bool stOnly)
    {
        var adapter = Volatile.Read(ref active);
        if (stOnly || adapter == null || adapter.disposed || !adapter.framework.IsInFrameworkUpdateThread ||
            !adapter.preferences.Current.AllianceHealing || adapter.wrath is not { } binding ||
            adapter.PartySupport is not { } support)
            return false;
        try
        {
            if (!support.CanCheckAlliance(canHeal)) return false;
            var locked = adapter.manualLock?.Invoke() ?? 0;
            if (adapter.borrowedTarget?.Invoke() == true || locked != 0 && !support.IsAllianceEnemyLock(locked))
                return support.SkipAlliance("借用或手选");
            return support.TryAllianceHeal(binding.Alliance, binding.ActionReady);
        }
        catch (Exception error)
        {
            adapter.Warn(error);
            return false;
        }
    }
}

// Read the current Wrath provider and effective settings (including IPC leases).
// Do not change its party, selected target, combo buttons, timers or enabled presets.
internal sealed class WrathAllianceHealing
{
    private readonly FieldInfo config, timeToHeal, throttle, raidwide, tankbuster;
    private readonly PropertyInfo autoActions, mode, queueWindow, settings, single, area, count, delay;
    private readonly Func<float> remaining;
    private readonly PropertyInfo autoRez, outOfParty, swiftRequired, autoCleanse;
    internal readonly Func<ulong, TimeSpan> TimeDead;

    internal WrathAllianceHealing(Assembly assembly)
    {
        var controller = assembly.GetType("WrathCombo.AutoRotation.AutoRotationController", true)!;
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        FieldInfo Field(string name) => controller.GetField(name, flags) ?? throw new MissingFieldException(name);
        static PropertyInfo Property(Type type, string name) =>
            type.GetProperty(name) ?? throw new MissingMemberException(type.FullName, name);
        config = Field("cfg");
        timeToHeal = Field("TimeToHeal");
        throttle = Field("HealThrottle");
        raidwide = Field("AutorotRaidwiding");
        tankbuster = Field("TankbusterHandled");
        autoActions = controller.GetProperty("_autoActions", flags) ?? throw new MissingMemberException("_autoActions");
        mode = Property(config.FieldType, "HealerRotationMode");
        queueWindow = Property(config.FieldType, "QueueWindow");
        settings = Property(config.FieldType, "HealerSettings");
        single = Property(settings.PropertyType, "SingleTargetHPP");
        area = Property(settings.PropertyType, "AoETargetHPP");
        count = Property(settings.PropertyType, "AoEHealTargetCount");
        delay = Property(settings.PropertyType, "HealDelay");
        autoRez = Property(settings.PropertyType, "AutoRez");
        outOfParty = Property(settings.PropertyType, "AutoRezOutOfParty");
        swiftRequired = Property(settings.PropertyType, "AutoRezRequireSwift");
        autoCleanse = Property(settings.PropertyType, "AutoCleanse");
        var functions = assembly.GetType("WrathCombo.CustomComboNS.Functions.CustomComboFunctions", true)!;
        remaining = Property(functions, "RemainingGCD").GetMethod!.CreateDelegate<Func<float>>();
        TimeDead = functions.GetMethod("TimeSpentDead", [typeof(ulong)])!.CreateDelegate<Func<ulong, TimeSpan>>();
    }

    internal bool CanCoordinateRaise(uint job) =>
        config.GetValue(null) is { } cfg &&
        mode.GetValue(cfg)?.ToString() is "Lowest_Current" or "Highest_Current" &&
        autoActions.GetValue(null) is IDictionary actions && HasSingleHeal(actions, job) &&
        settings.GetValue(cfg) is { } heal && autoRez.GetValue(heal) is true && outOfParty.GetValue(heal) is true;

    private object? CurrentHealer => config.GetValue(null) is { } cfg ? settings.GetValue(cfg) : null;
    internal bool CleanseEnabled => CurrentHealer is { } heal && autoCleanse.GetValue(heal) is true;
    internal bool RequireSwift => CurrentHealer is not { } heal || swiftRequired.GetValue(heal) is not false;

    internal static bool HasSingleHeal(IDictionary actions, uint job)
    {
        foreach (DictionaryEntry pair in actions)
        {
            if (pair.Value is not true || pair.Key is not Enum preset) continue;
            if (job switch
            {
                24 => preset.ToString() is "WHM_SimpleSTHeals" or "WHM_STHeals",
                28 => preset.ToString() is "SCH_Simple_ST_Heal" or "SCH_ST_Heal",
                33 => preset.ToString() is "AST_Simple_ST_Heals" or "AST_ST_Heals",
                40 => preset.ToString() is "SGE_ST_Simple_Heal" or "SGE_ST_Advanced_Heal",
                _ => false,
            }) return true;
        }
        return false;
    }

    internal readonly record struct Limits(int Single, int Area, int Count, int Delay, float QueueWindow);

    internal Limits? Read(uint job, long now, out string reason)
    {
        // canHeal can still be false while Wrath is waiting for HealDelay or a cooldown.
        reason = "本队待治疗";
        if (timeToHeal.GetValue(null) != null) return null;
        reason = "治疗冷却";
        if (throttle.GetValue(null) is not long until || now < until) return null;
        reason = "预防伤害";
        if (raidwide.GetValue(null) is not false || tankbuster.GetValue(null) is not false) return null;
        reason = "手动治疗";
        if (config.GetValue(null) is not { } cfg ||
            mode.GetValue(cfg)?.ToString() is not ("Lowest_Current" or "Highest_Current")) return null;
        reason = "无单奶预设";
        if (autoActions.GetValue(null) is not IDictionary actions || !HasSingleHeal(actions, job)) return null;
        reason = "治疗设置";
        if (settings.GetValue(cfg) is not { } heal || single.GetValue(heal) is not int singleHp ||
            area.GetValue(heal) is not int areaHp || delay.GetValue(heal) is not int seconds ||
            queueWindow.GetValue(cfg) is not float window || !float.IsFinite(window))
            return null;
        return new(Math.Clamp(singleHp, 90, 100), Math.Clamp(areaHp, 0, 100),
            Math.Clamp(count.GetValue(heal) as int? ?? 2, 1, 8), Math.Max(0, seconds), Math.Clamp(window, 0f, 0.5f));
    }

    // Avoid expensive preset and party queries during the portion of the GCD that cannot queue.
    internal bool InQueueWindow(float window) => remaining() <= window;
    internal bool CanPrepare() => config.GetValue(null) is { } cfg &&
        (queueWindow.GetValue(cfg) is float window && InQueueWindow(Math.Clamp(window, 0f, 0.5f)) ||
         settings.GetValue(cfg) is { } heal && delay.GetValue(heal) is int seconds && seconds > 0);
}

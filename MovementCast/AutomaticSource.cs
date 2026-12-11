using System.Diagnostics;
using System.Reflection;

namespace LocalToolkit.MovementCast;

internal static class AutomaticSource
{
    // Positive identification only. In particular, an action-replacement hook can run for
    // a player's hotbar press. Seeing a plugin somewhere on the stack is not sufficient.
    internal static string? Identify()
    {
        var stack = new StackTrace(false);
        for (var i = 0; i < stack.FrameCount; i++)
        {
            var method = stack.GetFrame(i)?.GetMethod();
            var type = method?.DeclaringType;
            if (type?.FullName is not { } name || method == null) continue;
            if (Match(name, method.Name) is not { } source) continue;
            var assembly = type.Assembly.GetName();
            if (assembly.Name == source.Name && (source.Name == "AutoDuty"
                ? AutoDutyTargetPriorityAdapter.Supports(type.Assembly)
                : IsSupported(source, assembly.Version)))
                return source.Name;
        }
        return null;
    }

    private static readonly (string Name, Version Version) Wrath = ("WrathCombo", new(1, 0, 4, 27));
    private static readonly (string Name, Version Version) Quest = ("Questionable", new(15, 756, 3, 63));
    private static readonly (string Name, Version Version) Duty = ("AutoDuty", new(0, 0, 0, 399));
    private static readonly Version QuestUpdate = new(15, 756, 3, 64);
    private static readonly Version WrathUpdate = new(1, 0, 4, 29);

    private static bool IsSupported((string Name, Version Version) source, Version? version) =>
        version == source.Version || (source.Name switch
        {
            "Questionable" => version == QuestUpdate,
            "WrathCombo" => version == WrathUpdate,
            _ => false,
        });

    internal static (string Name, Version Version)? Match(string type, string method) => (type, method) switch
    {
        ("WrathCombo.AutoRotation.AutoRotationController", "Run" or "HandleTankbuster" or "HandleRaidwide" or "PreEmptiveHot" or "PreEmptiveShield" or "RezParty" or "CleanseParty" or "UpdateKardiaTarget") => Wrath,
        ("WrathCombo.AutoRotation.AutoRotationController+AutoRotationHelper", "ExecuteST" or "ExecuteAoE") => Wrath,
        ("Questionable.Controller.Steps.Interactions.ActionStep+UseOnObjectExecutor", "Start" or "Update") => Quest,
        ("Questionable.Controller.Steps.Interactions.ActionStep+UseMudraOnObjectExecutor", "Update") => Quest,
        ("Questionable.Controller.Steps.Interactions.ActionStep+TriggerStatusIfMissingExecutor", "Start") => Quest,
        ("Questionable.Controller.CombatModules.Mount128Module" or "Questionable.Controller.CombatModules.Mount147Module", "Update") => Quest,
        ("AutoDuty.Managers.ActionsManager+<>c__DisplayClass45_0", "<Action>b__1") => Duty,
        ("AutoDuty.Managers.ActionsManager+<>c", "<ForceAttack>b__16_0" or "<ForceAttack>b__16_2" or "<DutySpecificCode>b__58_17" or "<DutySpecificCode>b__58_23" or "<DutySpecificCode>b__58_29" or "<DutySpecificCode>b__58_33") => Duty,
        ("AutoDuty.Managers.ActionsManager", "PraeFrameworkUpdateMount") => Duty,
        _ => null
    };
}

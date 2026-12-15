using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Binding = LocalToolkit.BossRotationTargetAdapter.Bindings;

namespace LocalToolkit;

// Run only between AIHintsBuilder.Update and the live rotation tick. Do not register a preset:
// even the "transient" strategy IPC would replace AutoDuty's strategy on the same track.
internal sealed partial class BossPositionalGoal
{
    private readonly Binding binding;
    private readonly FieldInfo goals, movement, interact, special, recommended, gaze, jump, clearTarget, knockbacks;
    private readonly FieldInfo ai, forbidMovement, enabled, presets, modules, presetName, saved, temporary;
    private readonly PropertyInfo omnidirectional, dummy, disabled, moduleType;
    private readonly MethodInfo single, add;
    private readonly object rear, flank;

    internal BossPositionalGoal(Binding b)
    {
        binding = b;
        var assembly = b.Assembly;
        Type Type(string name) => assembly.GetType("BossMod." + name, true)!;
        var hints = Type("AIHints");
        var actor = Type("Actor");
        var side = Type("Positional");
        var manager = b.Update.DeclaringType!;
        var goal = assembly.GetType("BossMod.GoalFn") ??
            typeof(Func<,>).MakeGenericType(Type("WVec"), typeof(System.Numerics.Vector<float>));
        var preset = Type("Autorotation.Preset");
        var settings = Type("Autorotation.Preset+ModuleSettings");
        var config = Type("AI.AIConfig");
        FieldInfo Field(Type type, string name) => type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance) ?? throw new MissingFieldException(type.Name, name);
        goals = Field(hints, "GoalZones");
        single = hints.GetMethod("GoalSingleTarget", [actor, side, actor, Type("ActorState"), typeof(float), typeof(float)])!;
        var geometry = hints.GetMethod("GoalSingleTarget", [Type("WPos"), Type("Angle"), side, typeof(float), typeof(float)])!;
        add = goals.FieldType.GetMethod("Add", [goal])!;
        if (assembly.GetName().Name != "BossMod" || single.ReturnType != goal || add.ReturnType != typeof(void) ||
            !PluginCompatibility.MatchesMethods(assembly, b.Update, single, geometry, add, hints.GetMethod("Clear", System.Type.EmptyTypes)!))
            throw new NotSupportedException("BossMod 站位接口变化");
        rear = Enum.Parse(side, "Rear");
        flank = Enum.Parse(side, "Flank");
        movement = Field(hints, "ForcedMovement");
        interact = Field(hints, "InteractWithTarget");
        special = Field(hints, "ImminentSpecialMode");
        recommended = Field(hints, "RecommendedPositional");
        gaze = Field(hints, "ForbiddenDirections");
        jump = Field(hints, "WantJump");
        clearTarget = Field(hints, "WantClearTarget");
        knockbacks = Field(actor, "PendingKnockbacks");
        omnidirectional = actor.GetProperty("Omnidirectional")!;
        dummy = actor.GetProperty("IsStrikingDummy")!;
        disabled = manager.GetProperty("IsForceDisabled")!;
        ai = Field(manager, "_aiConfig");
        enabled = Field(config, "Enabled");
        forbidMovement = Field(config, "ForbidMovement");
        presets = Field(manager, "Presets");
        modules = Field(preset, "Modules");
        presetName = Field(preset, "Name");
        moduleType = settings.GetProperty("Type")!;
        saved = Field(settings, "SerializedSettings");
        temporary = Field(settings, "TransientSettings");
    }

    private bool HasOtherPositional(object manager, bool duty)
    {
        foreach (var preset in (IEnumerable)presets.GetValue(manager)!)
            foreach (var m in (IEnumerable)modules.GetValue(preset)!)
                if (moduleType.GetValue(m) is Type { FullName: "BossMod.Autorotation.MiscAI.GoToPositional" } &&
                    (!duty || presetName.GetValue(preset) is not "AutoDuty Passive" ||
                     saved.GetValue(m) is not ICollection { Count: 0 } || temporary.GetValue(m) is not ICollection { Count: 0 }))
                    return true;
        return false;
    }

    internal string SoloStatus { get; private set; } = "";

    // Only use a virtual target for positioning. Reject ambiguous or conflicting AI hints,
    // including a pending target-clear request. This does not change the game's target.
    internal ulong SoloCandidate(object manager)
    {
        var hints = binding.Hints.GetValue(manager);
        var player = binding.Player.GetValue(manager);
        SoloStatus = "BossMod 正在同步或要求清空目标。";
        if (hints == null || player == null || clearTarget.GetValue(hints) is not false) return 0;
        ulong sole = 0;
        foreach (var id in binding.PotentialTargetIds(hints, alternativesOnly: true))
        {
            if (sole != 0)
            {
                SoloStatus = "BossMod 有多个可攻击候选，暂停单敌跟随。";
                return 0;
            }
            sole = id;
        }
        SoloStatus = sole == 0 ? "BossMod 暂无可攻击候选。" : "等待 BossMod 与唯一敌人的目标一致。";
        if (sole == 0 || !TargetAgrees(hints, player, sole, true)) return 0;
        SoloStatus = "等待唯一敌人稳定。";
        return sole;
    }

    private bool TargetAgrees(object hints, object player, ulong expected, bool allowUnselected)
    {
        if (binding.ForcedTarget.GetValue(hints) is { } forced)
            return Equals(binding.InstanceId.GetValue(forced), expected);
        return binding.TargetId.GetValue(player) is ulong id &&
            (id == expected || (allowUnselected && id is 0 or 0xE0000000));
    }

    private string? MovementBlock(object manager, ulong playerId, bool duty, out object hints, out object player, out object destination)
    {
        hints = player = destination = null!;
        var config = ai.GetValue(manager);
        if (disabled.GetValue(manager) is not false || forbidMovement.GetValue(config) is not false ||
            (!duty && enabled.GetValue(config) is not true))
            return "BossMod 自动移动未开启或已暂停。";
        hints = binding.Hints.GetValue(manager)!;
        player = binding.Player.GetValue(manager)!;
        if (hints == null || player == null || !Equals(binding.InstanceId.GetValue(player), playerId) || binding.InCombat.GetValue(player) is not true)
            return "等待 BossMod 同步战斗状态。";
        if (goals.GetValue(hints) is not ICollection { Count: 0 } empty ||
            movement.GetValue(hints) != null || interact.GetValue(hints) != null ||
            jump.GetValue(hints) is not false || clearTarget.GetValue(hints) is not false ||
            gaze.GetValue(hints) is not ICollection { Count: 0 } || knockbacks.GetValue(player) is not ICollection { Count: 0 } ||
            special.GetValue(hints) is not ITuple mode || Convert.ToInt32(mode[0]) != 0 ||
            recommended.GetValue(hints) is not ITuple prior || prior[0] != null)
            return "让出 BossMod 已有的移动或机制安排。";
        destination = empty;
        return null;
    }

    internal string Apply(object manager, ulong playerId, ulong targetId, MeleeSide side, float cushion, bool duty,
        bool allowUnselected)
    {
        if (MovementBlock(manager, playerId, duty, out var hints, out var player, out var destination) is { } reason)
            return reason;
        if (!TargetAgrees(hints, player, targetId, allowUnselected) || binding.PotentialTargets is not { } potential ||
            potential.List.GetValue(hints) is not IEnumerable enemies) return "等待 BossMod 和 WrathCombo 目标一致。";
        object? target = null;
        foreach (var enemy in enemies)
        {
            if (potential.Priority.GetValue(enemy) is not (int and >= 0) ||
                potential.Actor.GetValue(enemy) is not { } actor || !binding.IsValidEnemy(actor)) continue;
            if (target != null || !Equals(binding.InstanceId.GetValue(actor), targetId))
                return "存在其他可选敌人，等待单一目标。";
            target = actor;
        }
        if (target == null || omnidirectional.GetValue(target) is not false)
            return "目标不可用或不需要身位。";
        if (Equals(binding.TargetId.GetValue(target), playerId) && dummy.GetValue(target) is not true)
            return "目标正在攻击你。";
        if (HasOtherPositional(manager, duty))
            return "其他预设已安排身位。";
        var actors = binding.Actors.GetValue(binding.World.GetValue(manager));
        var zone = single.Invoke(hints, [target, side == MeleeSide.Rear ? rear : flank, player, actors, 3f, cushion]);
        add.Invoke(destination, [zone]);
        return Submitted;
    }

    internal const string Submitted = "已向 BossMod 提交本帧的站位偏好。";
}

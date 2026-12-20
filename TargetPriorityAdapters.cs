using System.Globalization;
using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class TargetPriorityAdapters : IDisposable
{
    private const string CallbackPrefix = "LocalToolkit.TargetPriority";
    private enum LeaseState { Active, UserRevoked, Ended }

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IPluginLog log;
    private readonly Func<WrathIpcAvailability> availability;
    private readonly ICallGateSubscriber<bool> ready;
    private readonly ICallGateSubscriber<string, string, string, Guid?> register;
    private readonly ICallGateSubscriber<object, object> getOption;
    private readonly ICallGateSubscriber<Guid, object, object, int> setOption;
    private readonly ICallGateSubscriber<Guid, object> release;

    private SelectionLease? lease;
    private SelectionContract? contract;
    private (bool ManualDps, bool ManualHealer) leasedMode;
    private (bool ManualDps, bool ManualHealer)? requestedMode;
    private bool rebindAfterDisconnect;
    private bool revokedByUser;
    private long checkAfter;
    private string? issue;

    internal TargetPriorityAdapters(IDalamudPluginInterface pluginInterface, IPluginLog log,
        Func<WrathIpcAvailability> availability)
    {
        this.pluginInterface = pluginInterface;
        this.log = log;
        this.availability = availability;
        ready = pluginInterface.GetIpcSubscriber<bool>("WrathCombo.IPCReady");
        register = pluginInterface.GetIpcSubscriber<string, string, string, Guid?>("WrathCombo.RegisterForLeaseWithCallback");
        getOption = pluginInterface.GetIpcSubscriber<object, object>("WrathCombo.GetAutoRotationConfigState");
        setOption = pluginInterface.GetIpcSubscriber<Guid, object, object, int>("WrathCombo.SetAutoRotationConfigState");
        release = pluginInterface.GetIpcSubscriber<Guid, object>("WrathCombo.ReleaseControl");
    }

    // For party support the game target stays on the ally. Wrath selects enemies independently.
    private static (bool ManualDps, bool ManualHealer) SelectionMode(ulong lockedId, bool partySupport) =>
        (lockedId != 0 && !partySupport, lockedId != 0);

    // A hostile target in an alliance raid locks only damage. Leave Wrath's healer mode untouched.
    private static (bool ManualDps, bool ManualHealer) ResolveSelectionMode(ulong lockedId, bool partySupport, bool allianceEnemy) =>
        allianceEnemy && lockedId != 0 && !partySupport ? (true, false) : SelectionMode(lockedId, partySupport);

    // Call on the game framework thread. Release our old lease on mode changes so the current
    // user settings and any compatible selections held by other leases can be read again.
    internal string? Apply(ulong lockedId, bool partySupport = false, bool allianceEnemy = false)
    {
        if (lease is { State: not LeaseState.Active } cancelled)
        {
            revokedByUser = cancelled.State == LeaseState.UserRevoked;
            ReleaseLease(notifyWrath: false);
            checkAfter = 0;
        }

        var mode = ResolveSelectionMode(lockedId, partySupport, allianceEnemy);
        var now = Environment.TickCount64;
        if (requestedMode == mode && now < checkAfter)
            return issue;
        requestedMode = mode;
        checkAfter = now + 1_500;

        try
        {
            if (revokedByUser)
                return Report("WrathCombo 已手动撤销工具箱的选敌租约。");

            if (contract != null && !IsCurrent(contract))
            {
                // A reload may reuse the IPC channel name but never the previous lease.
                ReleaseLease(notifyWrath: false);
                contract = null;
            }
            if (!ready.HasFunction || !ready.InvokeFunc())
            {
                rebindAfterDisconnect = true;
                return Report("WrathCombo 的协调接口尚未就绪。");
            }

            var ipc = availability();
            if (ipc != WrathIpcAvailability.Enabled)
            {
                rebindAfterDisconnect = true;
                if (ipc == WrathIpcAvailability.Disabled)
                    ReleaseLease(notifyWrath: false);
                return Report(ipc switch
                {
                    WrathIpcAvailability.Pending => "WrathCombo 正在后台检查协调接口状态。",
                    WrathIpcAvailability.Disabled => "WrathCombo 的协调接口已停用。",
                    _ => "WrathCombo 的后台协调接口尚未就绪。",
                });
            }

            if (!register.HasFunction || !getOption.HasFunction || !setOption.HasFunction || !release.HasAction)
                return Report("WrathCombo 的选敌租约接口尚未就绪。");

            if (contract == null)
            {
                if (!WrathApiContract.TryGet(pluginInterface, out var api))
                    return Report("无法识别当前 WrathCombo 提供的选敌接口。");
                try { contract = new SelectionContract(api); }
                catch (Exception error) { return Report("WrathCombo 选敌选项不兼容，已暂停租约。", error); }
            }
            var options = contract;
            if (lease is null || leasedMode != mode || rebindAfterDisconnect)
            {
                ReleaseLease();
                rebindAfterDisconnect = false;
                if (!TryApplyLease(options, mode, out var failure))
                    return Report(failure);
            }

            checkAfter = now + 250;
            if (!Read(options.DpsHard, out var dpsHard) || dpsHard != 0 ||
                !Read(options.HealerHard, out var healerHard) || healerHard != 0 ||
                !Read(options.DpsMode, out var dpsMode) || !Read(options.HealerMode, out var healerMode))
            {
                return Report("无法确认 WrathCombo 已关闭硬目标写入，请检查其他协调设置。");
            }

            var modeMatches = (mode.ManualDps ? dpsMode == options.ManualDps : options.AutomaticDps.Contains(dpsMode)) &&
                (mode.ManualHealer ? healerMode == options.ManualHealer :
                    options.AutomaticHealer.Contains(healerMode) || mode.ManualDps && healerMode == options.ManualHealer);
            return Report(modeMatches ? null : "WrathCombo 的选敌模式已被其他设置覆盖。");
        }
        catch (Exception ex)
        {
            return Report("WrathCombo 的协调接口发生错误。", ex);
        }
    }

    private bool IsCurrent(SelectionContract options) =>
        pluginInterface.GetPlugin(options.Plugin) is { InternalName: "WrathCombo", IsLoaded: true };

    private bool TryApplyLease(SelectionContract options, (bool ManualDps, bool ManualHealer) mode, out string failure)
    {
        failure = "无法读取 WrathCombo 的现有选敌模式。";
        if (!Read(options.DpsMode, out var dpsMode) || !Read(options.HealerMode, out var healerMode) ||
            !Read(options.DpsHard, out _) || !Read(options.HealerHard, out _) ||
            (!options.AutomaticDps.Contains(dpsMode) && dpsMode != options.ManualDps && dpsMode != options.TankTarget) ||
            (!options.AutomaticHealer.Contains(healerMode) && healerMode != options.ManualHealer))
            return false;

        failure = "WrathCombo 未授予选敌协调租约。";
        var registration = new SelectionLease(options,
            pluginInterface.GetIpcProvider<int, string, object>(CallbackPrefix + ".WrathComboCallback"));
        lease = registration;
        var complete = false;
        try
        {
            registration.Callback.RegisterAction(registration.Cancel);
            if (register.InvokeFunc("LocalToolkit", "自用工具箱手动目标优先", CallbackPrefix) is not { } current || current == Guid.Empty)
                return false;
            registration.Id = current;

            if (!Set(current, options.DpsHard, false, out failure) ||
                !Set(current, options.HealerHard, false, out failure))
                return false;

            if ((mode.ManualDps || !options.AutomaticDps.Contains(dpsMode)) &&
                !Set(current, options.DpsMode, mode.ManualDps ? options.ManualDps : options.Nearest, out failure))
                return false;
            if (mode != (true, false) && (mode.ManualHealer || !options.AutomaticHealer.Contains(healerMode)) &&
                !Set(current, options.HealerMode, mode.ManualHealer ? options.ManualHealer : options.LowestHealth, out failure))
                return false;

            leasedMode = mode;
            complete = true;
            return true;
        }
        finally
        {
            if (!complete)
                ReleaseLease();
        }
    }

    private bool Read(Option option, out int value)
    {
        var raw = getOption.InvokeFunc(option.Id);
        if (raw is IConvertible setting && (raw is int || raw.GetType() == option.Type))
        {
            value = setting.ToInt32(CultureInfo.InvariantCulture);
            return option.Type != typeof(bool) || value is 0 or 1;
        }

        value = default;
        return false;
    }

    private bool Set(Guid current, Option option, object value, out string failure)
    {
        var result = setOption.InvokeFunc(current, option.Id, value);
        failure = $"WrathCombo 拒绝设置 {option.Name}，状态码 {result}。";
        return result == contract!.Applied || result == contract.Duplicate;
    }

    private string? Report(string? message, Exception? exception = null)
    {
        if (exception is not null && issue != message)
            log.Warning(exception, "手动目标优先与 WrathCombo 协调时发生错误");
        issue = message;
        return issue;
    }

    private void ReleaseLease(bool notifyWrath = true)
    {
        if (lease is not { } current)
            return;
        lease = null;
        try
        {
            if (notifyWrath && current.Id != Guid.Empty && current.State == LeaseState.Active &&
                release.HasAction && contract != null && IsCurrent(contract))
                release.InvokeAction(current.Id);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "无法释放手动目标优先向 WrathCombo 申请的租约");
        }
        finally
        {
            try { current.Callback.UnregisterAction(); }
            catch (Exception ex) { log.Warning(ex, "无法注销手动目标优先的 WrathCombo 回调"); }
        }
    }

    internal void Release()
    {
        ReleaseLease();
        contract = null;
        requestedMode = null;
        rebindAfterDisconnect = false;
        revokedByUser = false;
        checkAfter = 0;
        issue = null;
    }

    public void Dispose() => Release();

    private sealed class SelectionLease(SelectionContract options, ICallGateProvider<int, string, object> callback)
    {
        private int state;

        internal readonly ICallGateProvider<int, string, object> Callback = callback;
        internal Guid Id;
        internal LeaseState State => (LeaseState)Volatile.Read(ref state);

        // Wrath invokes this on the cancellation thread, before removing the lease.
        internal void Cancel(int reason, string _)
        {
            if (reason != options.Released)
                Volatile.Write(ref state, (int)(reason == options.Revoked ? LeaseState.UserRevoked : LeaseState.Ended));
        }
    }

    private sealed record Option(string Name, int Id, Type Type);

    // Only the provider's own API describes its option IDs. Resolve names once per load,
    // validate the documented value types before registering, and never persist this mapping.
    private sealed class SelectionContract
    {
        internal readonly Assembly Plugin;
        internal readonly Option DpsMode, HealerMode, DpsHard, HealerHard;
        internal readonly int ManualDps, ManualHealer, TankTarget, Nearest, LowestHealth, Applied, Duplicate, Revoked, Released;
        internal readonly HashSet<int> AutomaticDps, AutomaticHealer;

        internal SelectionContract(WrathApiContract api)
        {
            Plugin = api.Plugin;
            Type Resolve(string name)
            {
                var type = api.Assembly.GetType("WrathCombo.API.Enum." + name, throwOnError: true)!;
                if (!type.IsEnum || Enum.GetUnderlyingType(type) != typeof(int) ||
                    Enum.GetValues(type).Cast<int>().Distinct().Count() != Enum.GetNames(type).Length)
                    throw new InvalidOperationException($"WrathCombo 的 {name} 枚举不兼容。");
                return type;
            }
            static int Id(Type type, string name) => (int)Enum.Parse(type, name);
            var options = Resolve("AutoRotationConfigOption");
            var dps = Resolve("DPSRotationMode");
            var healer = Resolve("HealerRotationMode");
            var result = Resolve("SetResult");
            var cancellation = Resolve("CancellationReason");
            Option Setting(string name, Type type)
            {
                var attribute = options.GetField(name)?.CustomAttributes.SingleOrDefault(a =>
                    a.AttributeType.FullName == "WrathCombo.API.Attribute.ConfigValueTypeAttribute");
                if (attribute?.ConstructorArguments is not [{ Value: Type valueType }] || valueType != type)
                    throw new InvalidOperationException($"WrathCombo 的 {name} 选项类型已变化。");
                return new(name, Id(options, name), type);
            }
            DpsMode = Setting("DPSRotationMode", dps);
            HealerMode = Setting("HealerRotationMode", healer);
            DpsHard = Setting("DPSAlwaysHardTarget", typeof(bool));
            HealerHard = Setting("HealerAlwaysHardTarget", typeof(bool));
            ManualDps = Id(dps, "Manual");
            ManualHealer = Id(healer, "Manual");
            TankTarget = Id(dps, "Tank_Target");
            Nearest = Id(dps, "Nearest");
            LowestHealth = Id(healer, "Lowest_Current");
            AutomaticDps = [Nearest, Id(dps, "Highest_Max"), Id(dps, "Lowest_Max"), Id(dps, "Highest_Current"),
                Id(dps, "Lowest_Current"), Id(dps, "Furthest")];
            AutomaticHealer = [LowestHealth, Id(healer, "Highest_Current")];
            Applied = Id(result, "Okay");
            Duplicate = Id(result, "Duplicate");
            Revoked = Id(cancellation, "WrathUserManuallyCancelled");
            Released = Id(cancellation, "LeaseeReleased");
        }
    }
}

using System.Globalization;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class TargetPriorityAdapters : IDisposable
{
    private const int Manual = 0;
    private const int NearestDps = 6;
    private const int LowestHealthHealer = 2;
    private const int Applied = 0;
    private const int Duplicate = 13;
    // Verified on WrathCombo.API 1.0.4.27 and 1.0.4.29.
    private enum Option
    {
        DpsMode = 1,
        HealerMode = 2,
        DpsAlwaysHardTarget = 19,
        HealerAlwaysHardTarget = 20,
    }

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IPluginLog log;
    private readonly Func<WrathIpcAvailability> availability;
    private readonly ICallGateSubscriber<bool> ready;
    private readonly ICallGateSubscriber<string, string, Guid?> register;
    private readonly ICallGateSubscriber<object, object> getOption;
    private readonly ICallGateSubscriber<Guid, object, object, int> setOption;
    private readonly ICallGateSubscriber<Guid, object> release;

    private Guid? lease;
    private bool leasedLocked;
    private bool? requestedLocked;
    private bool rebindAfterDisconnect;
    private long checkAfter;
    private string? issue;

    internal TargetPriorityAdapters(IDalamudPluginInterface pluginInterface, IPluginLog log,
        Func<WrathIpcAvailability> availability)
    {
        this.pluginInterface = pluginInterface;
        this.log = log;
        this.availability = availability;
        ready = pluginInterface.GetIpcSubscriber<bool>("WrathCombo.IPCReady");
        register = pluginInterface.GetIpcSubscriber<string, string, Guid?>("WrathCombo.RegisterForLease");
        getOption = pluginInterface.GetIpcSubscriber<object, object>("WrathCombo.GetAutoRotationConfigState");
        setOption = pluginInterface.GetIpcSubscriber<Guid, object, object, int>("WrathCombo.SetAutoRotationConfigState");
        release = pluginInterface.GetIpcSubscriber<Guid, object>("WrathCombo.ReleaseControl");
    }

    // Call on the game framework thread. Release our old lease on mode changes so the current
    // user settings and any compatible selections held by other leases can be read again.
    internal string? Apply(ulong lockedId)
    {
        var locked = lockedId != 0;
        var now = Environment.TickCount64;
        if (requestedLocked == locked && now < checkAfter)
            return issue;
        requestedLocked = locked;
        checkAfter = now + 1_500;

        try
        {
            var wrath = pluginInterface.InstalledPlugins.FirstOrDefault(
                plugin => plugin.InternalName == "WrathCombo" && plugin.IsLoaded);
            if (wrath is null || !ready.HasFunction || !ready.InvokeFunc())
            {
                rebindAfterDisconnect = true;
                return Report("WrathCombo 的协调接口尚未就绪。");
            }

            var ipc = availability();
            if (ipc != WrathIpcAvailability.Enabled)
            {
                rebindAfterDisconnect = true;
                if (ipc == WrathIpcAvailability.Disabled)
                    lease = null;
                return Report(ipc switch
                {
                    WrathIpcAvailability.Pending => "WrathCombo 正在后台检查协调接口状态。",
                    WrathIpcAvailability.Disabled => "WrathCombo 的协调接口已停用。",
                    _ => $"WrathCombo {wrath.Version} 的后台协调接口尚未就绪。",
                });
            }

            if (!register.HasFunction || !getOption.HasFunction || !setOption.HasFunction || !release.HasAction)
                return Report("WrathCombo 的选敌租约接口尚未就绪。");

            if (lease is null || leasedLocked != locked || rebindAfterDisconnect)
            {
                ReleaseLease();
                rebindAfterDisconnect = false;
                if (!TryApplyLease(locked, out var failure))
                    return Report(failure);
            }

            checkAfter = now + 250;
            if (!Read(Option.DpsAlwaysHardTarget, out var dpsHard) || dpsHard != 0 ||
                !Read(Option.HealerAlwaysHardTarget, out var healerHard) || healerHard != 0 ||
                !Read(Option.DpsMode, out var dpsMode) || !Read(Option.HealerMode, out var healerMode))
            {
                return Report("无法确认 WrathCombo 已关闭硬目标写入，请检查其他协调设置。");
            }

            var modeMatches = locked
                ? dpsMode == Manual && healerMode == Manual
                : IsAutomaticDpsMode(dpsMode) && IsAutomaticHealerMode(healerMode);
            return Report(modeMatches ? null : "WrathCombo 的选敌模式已被其他设置覆盖。");
        }
        catch (Exception ex)
        {
            return Report("WrathCombo 的协调接口发生错误。", ex);
        }
    }

    private bool TryApplyLease(bool locked, out string failure)
    {
        failure = "无法读取 WrathCombo 的现有选敌模式。";
        if (!Read(Option.DpsMode, out var dpsMode) || !Read(Option.HealerMode, out var healerMode) ||
            dpsMode is < 0 or > 7 || healerMode is < 0 or > 2)
            return false;

        failure = "WrathCombo 未授予选敌协调租约。";
        lease = register.InvokeFunc("LocalToolkit", "自用工具箱手动目标优先");
        if (lease is not { } current || current == Guid.Empty)
        {
            lease = null;
            return false;
        }

        var complete = false;
        try
        {
            if (!Set(current, Option.DpsAlwaysHardTarget, false, out failure) ||
                !Set(current, Option.HealerAlwaysHardTarget, false, out failure))
                return false;

            if (locked)
            {
                if (!Set(current, Option.DpsMode, Manual, out failure) ||
                    !Set(current, Option.HealerMode, Manual, out failure))
                    return false;
            }
            else if ((!IsAutomaticDpsMode(dpsMode) && !Set(current, Option.DpsMode, NearestDps, out failure)) ||
                (!IsAutomaticHealerMode(healerMode) && !Set(current, Option.HealerMode, LowestHealthHealer, out failure)))
            {
                return false;
            }

            leasedLocked = locked;
            complete = true;
            return true;
        }
        finally
        {
            if (!complete)
                ReleaseLease();
        }
    }

    // Tank_Target (5) consumes the current hard target when playing tank.
    private static bool IsAutomaticDpsMode(int mode) => mode is >= 1 and <= 7 and not 5;

    private static bool IsAutomaticHealerMode(int mode) => mode is 1 or 2;

    private bool Read(Option option, out int value)
    {
        if (getOption.InvokeFunc((int)option) is IConvertible setting)
        {
            value = setting.ToInt32(CultureInfo.InvariantCulture);
            return true;
        }

        value = default;
        return false;
    }

    private bool Set(Guid current, Option option, object value, out string failure)
    {
        var result = setOption.InvokeFunc(current, (int)option, value);
        failure = $"WrathCombo 拒绝设置 {option}，状态码 {result}。";
        return result is Applied or Duplicate;
    }

    private string? Report(string? message, Exception? exception = null)
    {
        if (exception is not null && issue != message)
            log.Warning(exception, "手动目标优先与 WrathCombo 协调时发生错误");
        issue = message;
        return issue;
    }

    private void ReleaseLease()
    {
        if (lease is not { } current)
            return;
        lease = null;
        try
        {
            if (release.HasAction)
                release.InvokeAction(current);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "无法释放手动目标优先向 WrathCombo 申请的租约");
        }
    }

    internal void Release()
    {
        ReleaseLease();
        requestedLocked = null;
        rebindAfterDisconnect = false;
        checkAfter = 0;
        issue = null;
    }

    public void Dispose() => Release();
}

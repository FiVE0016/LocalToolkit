using System.Reflection;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// BossMod persists AI.Enabled but creates its follow picker with no selection.
// Issue the same command as choosing #0, at most once per login. Never fight a later manual change.
internal sealed class BossLoginFollow(IDalamudPluginInterface pi, ICommandManager commands, IPluginLog log, bool alreadyLoggedIn)
{
    private const BindingFlags PrivateField = BindingFlags.NonPublic | BindingFlags.Instance;
    private bool freshLogin = !alreadyLoggedIn;
    private bool done;
    private bool verifying;
    private long nextCheck;
    private long deadline;

    internal string? Status { get; private set; }

    // On a toolkit hot reload do not re-enable AI that was deliberately turned off.
    internal static bool ShouldFollow(int slot, bool aiEnabled, bool freshLogin) =>
        slot == -1 && (freshLogin || aiEnabled);

    internal void Update(bool enabled, bool loggedIn, bool ready)
    {
        if (!loggedIn || !enabled)
        {
            freshLogin = true;
            done = verifying = false;
            nextCheck = deadline = 0;
            Status = null;
            return;
        }
        if (done || !ready) return;
        var now = Environment.TickCount64;
        if (now < nextCheck) return;
        nextCheck = now + 500;
        if (deadline == 0) deadline = now + 90_000;
        if (now >= deadline)
        {
            Finish(verifying ? "未确认跟随自己，请检查 BossMod。" : "等待 BossMod 超时，本次登录已跳过。");
            return;
        }

        try
        {
            if (!commands.Commands.ContainsKey("/vbmai") || FindWindow() is not { } ai || !ai.DrawConditions())
            {
                Status = "等待 BossMod 识别角色。";
                return;
            }
            var type = ai.GetType();
            if (type.GetField("_masterSlot", PrivateField)?.GetValue(ai) is not int slot ||
                type.GetField("_config", PrivateField)?.GetValue(ai) is not { } config ||
                config.GetType().GetField("Enabled")?.GetValue(config) is not bool aiEnabled)
            {
                Finish("跟随接口不匹配，已保留 BossMod 当前设置。");
                return;
            }
            if (verifying)
            {
                if (slot == 0 && aiEnabled) Finish("已确认跟随自己（#0）。");
                else if (slot > 0) Finish("已选择队友，保留当前跟随。");
                return;
            }
            if (!ShouldFollow(slot, aiEnabled, freshLogin))
            {
                Finish(slot == 0 && aiEnabled ? "已在跟随自己（#0）。" :
                    slot > 0 ? "已选择队友，保留当前跟随。" : "本次重载保留 AI 停用状态。");
                return;
            }

            // /vbmai uses one-based slots. The follow picker uses zero-based slots.
            verifying = true;
            deadline = now + 5_000;
            Status = "正在确认跟随自己。";
            if (!commands.ProcessCommand("/vbmai follow slot1"))
                Finish("BossMod 未接受跟随命令。");
        }
        catch (Exception error)
        {
            Finish($"跟随自己未完成。{DiagnosticPrivacy.Error(error)}");
        }
    }

    private IWindow? FindWindow()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name != "BossMod" || pi.GetPlugin(assembly) is not { IsLoaded: true } ||
                assembly.GetType("BossMod.Service")?.GetField("WindowSystem")?.GetValue(null) is not IWindowSystem windows)
                continue;
            var type = assembly.GetType("BossMod.AI.AIWindow");
            return windows.Windows.FirstOrDefault(w => w.GetType() == type);
        }
        return null;
    }

    private void Finish(string message)
    {
        done = true;
        Status = message;
        log.Information("[BossMod 联动] {Status}", message);
    }
}

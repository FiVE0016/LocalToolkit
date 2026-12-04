using Dalamud.Game.Config;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class IncomingAutoTargetModule(IGameConfig config, IFramework framework, IClientState client, IPluginLog log)
{
    internal string? Status { get; private set; }

    internal bool TryGetEnabled(out bool enabled)
    {
        enabled = false;
        if (!client.IsLoggedIn || !config.TryGet(UiControlOption.AutoTarget, out uint value) || value > 1)
            return false;
        enabled = value == 1;
        return true;
    }

    internal void SetEnabled(bool enabled) => _ = framework.RunOnFrameworkThread(() =>
    {
        try
        {
            if (!TryGetEnabled(out var previous))
            {
                Status = "角色设置尚未就绪。";
                return;
            }
            if (previous != enabled)
            {
                config.Set(UiControlOption.AutoTarget, enabled);
                if (!TryGetEnabled(out var applied) || applied != enabled)
                    throw new InvalidOperationException("受击选敌设置的读回值与请求不同。");
                log.Information("已{State}游戏原生受击选敌。", enabled ? "开启" : "关闭");
            }
            Status = null;
        }
        catch (Exception error)
        {
            Status = "无法保存游戏设置，请查看卫月日志。";
            log.Warning(error, "无法保存游戏原生受击选敌设置。");
        }
    });
}

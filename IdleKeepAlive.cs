using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace LocalToolkit;

internal sealed unsafe class IdleKeepAlive : IDisposable
{
    private const uint KeyDown = 0x0100;
    private const uint KeyUp = 0x0101;
    private const uint LeftControl = 0xA2;
    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IPluginLog log;
    private long nextCheck;
    private long releaseAt;
    private long verifyAt;
    private long reportAgainAt;
    private nint pressedWindow;
    private float elapsedBefore;

    internal IdleKeepAlive(ToolboxPreferences preferences, IFramework framework, IClientState client, IPluginLog log)
    {
        this.preferences = preferences;
        this.framework = framework;
        this.client = client;
        this.log = log;
        framework.Update += Update;
        log.Information("[防挂机登出] 模块已就绪，开关{State}。", Enabled ? "已启用" : "已关闭");
    }

    internal bool Enabled => preferences.Current.PreventIdleLogout;
    internal void SetEnabled(bool enabled) => preferences.Update(config => config.PreventIdleLogout = enabled);

    private void Update(IFramework _)
    {
        var now = Environment.TickCount64;
        if (pressedWindow != 0 && (now >= releaseAt || !Enabled || !client.IsLoggedIn))
            ReleaseKey();
        if (!Enabled || !client.IsLoggedIn)
        {
            verifyAt = 0;
            return;
        }
        if (verifyAt != 0 && now >= verifyAt)
        {
            verifyAt = 0;
            var elapsedAfter = ReadIdleTime();
            if (float.IsFinite(elapsedAfter) && now >= reportAgainAt)
            {
                reportAgainAt = now + 60_000;
                log.Information("[防挂机登出] 输入计时：{Before:F1} 秒 → {After:F1} 秒。", elapsedBefore, elapsedAfter);
            }
        }
        if (now < nextCheck)
            return;
        nextCheck = now + 10_000;
        var elapsed = ReadIdleTime();
        if (!float.IsFinite(elapsed) || elapsed <= 30 || GetAsyncKeyState(0x11) < 0)
            return;
        var game = GameFramework.Instance();
        var window = game != null && game->GameWindow != null ? game->GameWindow->WindowHandle : 0;
        if (window == 0 || !PostMessage(window, KeyDown, LeftControl, 0x001D0001))
            return;
        pressedWindow = window;
        releaseAt = now + 200;
        elapsedBefore = elapsed;
        verifyAt = now + 700;
    }

    private static float ReadIdleTime()
    {
        var timers = InputTimerModule.Instance();
        return timers == null ? float.NaN : Math.Max(timers->AfkTimer, Math.Max(timers->ContentInputTimer, timers->InputTimer));
    }

    private void ReleaseKey()
    {
        if (pressedWindow == 0)
            return;
        PostMessage(pressedWindow, KeyUp, LeftControl, unchecked((int)0xC01D0001));
        pressedWindow = 0;
    }

    public void Dispose()
    {
        framework.Update -= Update;
        ReleaseKey();
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nuint key, nint keyState);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}

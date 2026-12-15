using System.Reflection;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// Wrath reads localized resources for presets, but many controls in Config.Draw use literal strings.
// Keep the two layers independent so a changed screen cannot disable the verified resource entries.
internal sealed partial class WrathComboChinese : IPluginTranslation
{
    internal const string LanguageSource = "WrathCombo.Resources.Localization.UI.AutoRotation.AutoRotationUI";
    // Wrath skips OnLanguageChanged if the initial UI thread already has its requested culture.
    // In that case generated Culture properties stay null, but Text still knows the selected language.
    internal static FieldInfo? LanguageField(Assembly plugin) =>
        plugin.ManifestModule.ModuleVersionId == new Guid("484f5386-49db-45ed-99d9-5f49b28999f9")
            ? plugin.GetType("WrathCombo.Window.Text")?.GetField("_gameCulture", Callback) : null;
    private const string Owner = "local.localtoolkit.wrathcombo-chinese";
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                                         BindingFlags.Instance | BindingFlags.DeclaredOnly;
    private const BindingFlags Callback = BindingFlags.NonPublic | BindingFlags.Static;

    private sealed record Screen(string Type, string Method, string Hash, Dictionary<string, string> Text,
        int Literals, int Dynamic);
    private static readonly Dictionary<string, Screen> Screens =
        TranslationResource.Read<Screen[]>("WrathComboScreens").ToDictionary(s => s.Hash);
    private static readonly Dictionary<string, string> Display =
        TranslationResource.Read<Dictionary<string, string>>("WrathComboDisplay");
    private static bool IsDebug(Screen s) => s.Type.StartsWith("WrathCombo.Window.Tabs.Debug", StringComparison.Ordinal) ||
        s.Type.StartsWith("WrathCombo.Services.ActionRequestIPC.ActionRequestDebugUI", StringComparison.Ordinal);
    private static readonly Screen[] DebugScreens = Screens.Values.Where(IsDebug).ToArray();
    private readonly Queue<Screen> pending = new(Screens.Values.Where(s => !IsDebug(s)));
    private readonly List<TargetHarmonyPatch> patches = [];
    private readonly List<string> skipped = [];
    private readonly Assembly provider;
    private readonly IPluginLog log;
    private readonly ResourceTranslation resources;
    private int locations;
    private bool disposed;
    private bool debugRequested;
    private int RequestedCount => Screens.Count - (debugRequested ? 0 : DebugScreens.Length);

    internal WrathComboChinese(Assembly provider, IPluginLog log)
    {
        this.provider = provider;
        this.log = log;
        resources = new ResourceTranslation(provider, "zh-Hans", log);
        skipped.AddRange(resources.Unmatched);
    }

    public bool Pending => pending.Count != 0;
    public IReadOnlyList<string> Unmatched => skipped;
    public string Status => !resources.UsingChinese ? "随卫月语言切换，简体中文时生效" :
        (Pending ? $"正在检查界面 {RequestedCount - pending.Count}/{RequestedCount}" :
            $"界面 {patches.Count}/{RequestedCount} 个方法，{locations} 处显示位置") + $"。资源{resources.Status}" +
        (debugRequested ? "" : "。调试页按需加载");

    // Debug.Draw is a very large method. Only pay its compilation cost if Wrath opens that page.
    // This runs during the existing three-second scan, never inside a UI draw callback.
    private bool DebugOpen()
    {
        if (LanguageField(provider) == null) return false;
        var type = provider.GetType("WrathCombo.WrathCombo")!;
        var plugin = type.GetField("P", Members)!.GetValue(null);
        if (plugin == null) return false;
        var window = type.GetField("ConfigWindow", Members)!.GetValue(plugin);
        return window != null && window.GetType().GetProperty("OpenWindow", Members)?.GetValue(window)?.ToString() == "Debug";
    }

    private void RequestDebug()
    {
        if (debugRequested || disposed) return;
        debugRequested = true;
        foreach (var screen in DebugScreens) pending.Enqueue(screen);
    }

    public bool TryRecheck()
    {
        // A loaded assembly's method bodies cannot change in place. Reuse verified methods while
        // the provider, patch owner and resource accessors are unchanged.
        if (disposed || Pending || skipped.Count != 0 || patches.Count != RequestedCount ||
            patches.Any(p => !p.Installed) || !resources.VerifyResources()) return false;
        log.Information("[WrathCombo 汉化] 已复核当前实例。{Status}", Status);
        return true;
    }

    public void Refresh()
    {
        if (disposed) return;
        if (!Pending)
        {
            resources.Refresh();
            if (debugRequested || !DebugOpen()) return;
            RequestDebug();
        }
        // Spread Harmony compilation over multiple framework updates, like BossMod.
        var start = Environment.TickCount64;
        do
        {
            var screen = pending.Dequeue();
            try
            {
                var method = provider.GetType(screen.Type, true)!.GetMethods(Members)
                    .SingleOrDefault(m => m.Name == screen.Method && !m.ContainsGenericParameters &&
                                          PluginCompatibility.Fingerprint(m) == screen.Hash);
                if (method == null)
                {
                    skipped.Add($"{screen.Type}.{screen.Method}");
                    continue;
                }
                var patch = new TargetHarmonyPatch(method, typeof(WrathComboChinese).GetMethod(nameof(CreateDisplayPatch), Callback)!, Owner);
                patch.Install(asTranspiler: true);
                patches.Add(patch);
                locations += screen.Literals + screen.Dynamic;
            }
            catch (Exception error)
            {
                skipped.Add($"{screen.Type}.{screen.Method}");
                log.Warning(error, "[WrathCombo 汉化] 跳过 {Type}.{Method}，保留原文。", screen.Type, screen.Method);
            }
        } while (Pending && Environment.TickCount64 - start < 3);
        if (!Pending)
            log.Information("[WrathCombo 汉化] {Version} · {Status}，跳过 {Count} 项。",
                provider.GetName().Version?.ToString() ?? "未知", Status, skipped.Count);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pending.Clear();
        for (var i = patches.Count - 1; i >= 0; --i)
        {
            try { patches[i].Remove(); }
            catch (Exception error) { log.Warning(error, "[WrathCombo 汉化] 移除界面汉化时出错。"); }
        }
        patches.Clear();
        resources.Dispose();
    }
}

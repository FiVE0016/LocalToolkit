using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace LocalToolkit;

internal sealed unsafe class BossTargetPriorityAdapter(IDalamudPluginInterface pi, IPluginLog log) : IDisposable
{
    private static readonly Guid[] SupportedModules =
        [new("a39ad602-06fe-4b77-ac21-c2b918775787"), new("b3b2a890-5dbf-49a2-9327-d784998256c8")];
    private static readonly Guid HarmonyModule = new("dc2e7251-4b84-4883-90eb-eb05a041522c");
    private const string HarmonyHash = "FD77B88724F4104440DF0CF979A851D35EEC75EA3A7E86297D04ABE47C71AFF6";
    private static readonly MethodInfo Prefix = typeof(BossTargetPriorityAdapter).GetMethod(
        nameof(AllowTargetWrite), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static bool suppressHardTarget;

    private (MethodInfo Target, object Harmony, MethodInfo Unpatch)? patch;
    private bool patchInstalled;
    private long nextCheck;
    private long nextWarning;
    private string? problem;

    internal bool Ready => patchInstalled;

    internal static bool Supports(Assembly assembly) => SupportedModules.Contains(assembly.ManifestModule.ModuleVersionId);

    internal string? Refresh()
    {
        if (patchInstalled && patch is { } current &&
            pi.GetPlugin(current.Target.DeclaringType!.Assembly) is { IsLoaded: true })
            return problem;

        var now = Environment.TickCount64;
        if (now < nextCheck)
            return problem;
        nextCheck = now + 2_000;

        try
        {
            Release();
            RemovePatch();
            problem = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name is not ("BossMod" or "BossModReborn") ||
                    pi.GetPlugin(assembly) is not { IsLoaded: true })
                    continue;

                if (!Supports(assembly))
                {
                    problem = "当前 BossMod 版本未验证，无法拦截其自动切换主目标。";
                    continue;
                }

                InstallPatch(assembly);
                problem = null;
                log.Information("BossMod 主目标协调已就绪。");
                return problem;
            }
        }
        catch (Exception error)
        {
            if (now >= nextWarning)
            {
                nextWarning = now + 10_000;
                log.Warning(error, "暂时无法协调 BossMod 自动切换主目标。");
            }
            problem = "暂时无法拦截 BossMod 自动切换主目标。";
        }

        return problem;
    }

    internal void SetSuppression(bool value) => Volatile.Write(ref suppressHardTarget, value && Ready);

    internal void Release() => SetSuppression(false);

    private void InstallPatch(Assembly bossMod)
    {
        var executor = bossMod.GetType("BossMod.Interfaces.HintExecutor", throwOnError: true)!;
        var actor = bossMod.GetType("BossMod.Actor", throwOnError: true)!;
        // Dalamud can resolve the native struct through a different assembly context for BossMod.
        // The verified setter takes the slot address by value, regardless of that type identity.
        var setter = executor.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).SingleOrDefault(method =>
            method.Name == "SetTarget" && method.ReturnType == typeof(void) &&
            method.GetParameters() is [var target, var slot] && target.ParameterType == actor &&
            slot.ParameterType.IsPointer && slot.ParameterType.FullName == typeof(GameObject**).FullName);
        var bodySize = setter?.GetMethodBody()?.GetILAsByteArray()?.Length;
        if (setter == null || bodySize != 76)
            throw new InvalidOperationException($"BossMod 的选敌方法与已验证的结构不一致（{bodySize?.ToString() ?? "找不到签名"}）。");

        var assembly = LoadVerifiedHarmony();
        var harmonyType = assembly.GetType("HarmonyLib.Harmony", throwOnError: true)!;
        var methodType = assembly.GetType("HarmonyLib.HarmonyMethod", throwOnError: true)!;
        var harmony = Activator.CreateInstance(harmonyType, "local.localtoolkit.target-priority")!;
        var unpatch = harmonyType.GetMethod("Unpatch", [typeof(MethodBase), typeof(MethodInfo)])!;
        var install = harmonyType.GetMethod("Patch", [typeof(MethodBase), methodType, methodType, methodType, methodType])!;
        patch = (setter, harmony, unpatch);
        try
        {
            install.Invoke(harmony, [setter, Activator.CreateInstance(methodType, Prefix), null, null, null]);
            patchInstalled = true;
        }
        catch
        {
            RemovePatch();
            throw;
        }
    }

    internal static Assembly LoadVerifiedHarmony()
    {
        var context = AssemblyLoadContext.Default;
        var assembly = context.Assemblies.SingleOrDefault(item => item.GetName().Name == "0Harmony");
        var directory = Path.GetDirectoryName(typeof(IDalamudPlugin).Assembly.Location);
        var path = assembly?.Location;
        if (string.IsNullOrEmpty(path))
        {
            if (string.IsNullOrEmpty(directory))
                throw new InvalidOperationException("无法找到卫月提供的 Harmony 组件。");
            path = Path.Combine(directory, "0Harmony.dll");
        }
        using (var stream = File.OpenRead(path))
        {
            if (Convert.ToHexString(SHA256.HashData(stream)) != HarmonyHash)
                throw new InvalidOperationException("Harmony 文件与已验证的版本不一致。");
        }
        assembly ??= context.LoadFromAssemblyPath(path);
        if (assembly.ManifestModule.ModuleVersionId != HarmonyModule)
            throw new InvalidOperationException("Harmony 加载标识与已验证的版本不一致。");
        return assembly;
    }

    private void RemovePatch()
    {
        patchInstalled = false;
        if (patch is not { } current)
            return;
        current.Unpatch.Invoke(current.Harmony, [current.Target, Prefix]);
        patch = null;
    }

    private static bool AllowTargetWrite(nint __1)
    {
        if (!Volatile.Read(ref suppressHardTarget))
            return true;
        var system = TargetSystem.Instance();
        return system == null || __1 != (nint)(&system->Target);
    }

    public void Dispose()
    {
        Release();
        try { RemovePatch(); }
        catch (Exception error) { log.Warning(error, "未能卸载 BossMod 目标拦截回调。"); }
    }
}

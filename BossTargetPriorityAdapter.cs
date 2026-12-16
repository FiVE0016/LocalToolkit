using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace LocalToolkit;

internal sealed unsafe class BossTargetPriorityAdapter(IDalamudPluginInterface pi, IPluginLog log) : IDisposable
{
    private static readonly Guid[] LegacyModules =
        [new("a39ad602-06fe-4b77-ac21-c2b918775787"), new("b3b2a890-5dbf-49a2-9327-d784998256c8")];
    private static readonly Dictionary<Guid, string> ExecutorHashes = new()
    {
        [new("d05a085a-f693-454f-bdc4-d5806adc302a")] = "85970A4DDD13A533E73AAC6492CEC2652C6994C8066335B932C494FE9FB63CF2", // 7.5.8.19
        [new("5765b9ff-037d-449b-8524-fd4bf527b26b")] = "8B4188EFFA15D1173966DF8484558CDBD9934CCABF0BC229561567792DC33DD1", // 7.5.8.23
        [new("53eb154d-355b-4e6c-a422-13596c5c3a0d")] = "33B04FC749C64C52575953DE018A129DBDBBC59CC9B4EAD69317BA5495E89FE8", // 7.5.8.24
    };
    private static readonly Guid HarmonyModule = new("dc2e7251-4b84-4883-90eb-eb05a041522c");
    private const string HarmonyHash = "FD77B88724F4104440DF0CF979A851D35EEC75EA3A7E86297D04ABE47C71AFF6";
    private static readonly MethodInfo Prefix = typeof(BossTargetPriorityAdapter).GetMethod(
        nameof(AllowTargetWrite), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo ClearTranspiler = typeof(BossTargetPriorityAdapter).GetMethod(
        nameof(CreateClearTranspiler), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static Assembly? verifiedHarmony;
    private static bool suppressHardTarget;
    private static bool suppressInPvp;
    private TargetHarmonyPatch? autoTarget;
    private long nextPvpCheck;

    internal string? PvpStatus { get; private set; }

    private (MethodInfo Setter, MethodInfo? Execute, object Harmony, MethodInfo Unpatch)? patch;
    private bool patchInstalled;
    private long nextCheck;
    private long nextWarning;
    private string? problem;

    internal bool Ready => patchInstalled;

    internal static bool KnownModule(Assembly assembly) =>
        LegacyModules.Contains(assembly.ManifestModule.ModuleVersionId) ||
        ExecutorHashes.ContainsKey(assembly.ManifestModule.ModuleVersionId);

    internal static bool LegacyModule(Assembly assembly) =>
        LegacyModules.Contains(assembly.ManifestModule.ModuleVersionId);

    internal static bool Supports(Assembly assembly)
    {
        if (KnownModule(assembly)) return true;
        if (assembly.GetName().Name != "BossMod") return false;
        var executor = assembly.GetType("BossMod.Interfaces.HintExecutor");
        return executor?.GetMethod("Execute", BindingFlags.Instance | BindingFlags.Public, Type.EmptyTypes) is { } execute &&
            FindSetter(executor, assembly.GetType("BossMod.Actor")) is { } setter &&
            PluginCompatibility.MatchesMethods(assembly, setter, execute);
    }

    internal string? Refresh()
    {
        if (patchInstalled && patch is { } current &&
            pi.GetPlugin(current.Setter.DeclaringType!.Assembly) is { IsLoaded: true })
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
                    problem = "BossMod 主目标接口不匹配，已暂停拦截自动切换主目标。";
                    continue;
                }

                InstallPatch(assembly);
                problem = null;
                log.Information("BossMod 主目标协调已就绪，验证方式 {Mode}。", KnownModule(assembly) ? "已测版本" : "方法指纹");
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

    // Manual targeting releases its PvE lease on every PvP frame. The zone guard must survive that.
    internal void SetPvpSuppression(bool value) => Volatile.Write(ref suppressInPvp, value);

    internal void UpdatePvp(bool active)
    {
        if (!active)
        {
            if (suppressInPvp)
            {
                SetPvpSuppression(false);
                nextPvpCheck = 0;
                PvpStatus = null;
                log.Information("[BossMod 联动] 已解除 PvP 选敌保护。");
            }
            return;
        }
        var now = Environment.TickCount64;
        if (now < nextPvpCheck) return;
        nextPvpCheck = now + 2_000;
        SetPvpSuppression(true);
        var issue = Refresh();
        if (patchInstalled && patch is { } bound && autoTarget == null)
        {
            try
            {
                var boss = bound.Setter.Module.Assembly;
                var rotations = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => a.GetName().Name == "BossMod.Autorotation" &&
                        a.GetType("BossMod.Autorotation.MiscAI.AutoTarget")?.BaseType?.Assembly == boss);
                if (rotations != null && FindAutoTarget(boss, rotations) is { } method)
                {
                    var prefix = typeof(BossTargetPriorityAdapter).GetMethod(nameof(AllowAutoTarget),
                        BindingFlags.NonPublic | BindingFlags.Static)!;
                    var hook = new TargetHarmonyPatch(method, prefix, "local.localtoolkit.boss-pvp-target");
                    hook.Install();
                    autoTarget = hook;
                }
            }
            catch (Exception error)
            {
                if (now >= nextWarning)
                {
                    nextWarning = now + 30_000;
                    log.Warning(error, "[BossMod 联动] 无法暂停自动选敌模块，保留主目标保护。");
                }
            }
        }

        var state = !Ready ? issue ?? "PvP 中，等待 BossMod 的主目标接口。" :
            autoTarget == null ? "PvP 中，已拦截主目标修改，自动选敌模块未接入。" :
            "PvP 中，已暂停 BossMod 自动选敌并保护主目标。";
        if (PvpStatus != state) log.Information("[BossMod 联动] {State}", state);
        PvpStatus = state;
    }

    internal static MethodInfo? FindAutoTarget(Assembly boss, Assembly rotations)
    {
        var type = rotations.GetType("BossMod.Autorotation.MiscAI.AutoTarget");
        if (type?.BaseType?.Assembly != boss) return null;
        var method = type.GetMethod("Execute", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        return method != null && PluginCompatibility.MatchesMethods(rotations, method) ? method : null;
    }

    private static bool AllowAutoTarget() => !Volatile.Read(ref suppressInPvp);

    // The slot's native struct may come from a separate Dalamud load context.
    private static MethodInfo? FindSetter(Type executor, Type? actor) =>
        executor.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).SingleOrDefault(method =>
            method.Name == "SetTarget" && method.ReturnType == typeof(void) &&
            method.GetParameters() is [var target, var slot] && target.ParameterType == actor &&
            slot.ParameterType.IsPointer && slot.ParameterType.FullName == typeof(GameObject**).FullName);

    private void InstallPatch(Assembly bossMod)
    {
        var executor = bossMod.GetType("BossMod.Interfaces.HintExecutor", throwOnError: true)!;
        var setter = FindSetter(executor, bossMod.GetType("BossMod.Actor", throwOnError: true));
        var bodySize = setter?.GetMethodBody()?.GetILAsByteArray()?.Length;
        if (setter == null || bodySize != 76)
            throw new InvalidOperationException($"BossMod 的选敌方法与已验证的结构不一致（{bodySize?.ToString() ?? "找不到签名"}）。");

        MethodInfo? execute = null;
        if (!LegacyModule(bossMod))
        {
            execute = executor.GetMethod("Execute", BindingFlags.Instance | BindingFlags.Public, Type.EmptyTypes);
            if (execute?.ReturnType != typeof(void) || execute.GetMethodBody()?.GetILAsByteArray() is not { } il ||
                !(ExecutorHashes.TryGetValue(bossMod.ManifestModule.ModuleVersionId, out var executorHash)
                    ? Convert.ToHexString(SHA256.HashData(il)) == executorHash
                    : bossMod.GetName().Name == "BossMod" && PluginCompatibility.MatchesMethods(bossMod, setter, execute)))
                throw new InvalidOperationException("BossMod 的清除主目标指令与已验证的结构不一致。");
        }

        var assembly = LoadVerifiedHarmony();
        var harmonyType = assembly.GetType("HarmonyLib.Harmony", throwOnError: true)!;
        var methodType = assembly.GetType("HarmonyLib.HarmonyMethod", throwOnError: true)!;
        var harmony = Activator.CreateInstance(harmonyType, "local.localtoolkit.target-priority")!;
        var unpatch = harmonyType.GetMethod("Unpatch", [typeof(MethodBase), typeof(MethodInfo)])!;
        var install = harmonyType.GetMethod("Patch", [typeof(MethodBase), methodType, methodType, methodType, methodType])!;
        patch = (setter, execute, harmony, unpatch);
        try
        {
            install.Invoke(harmony, [setter, Activator.CreateInstance(methodType, Prefix), null, null, null]);
            if (execute != null)
                install.Invoke(harmony, [execute, null, null, Activator.CreateInstance(methodType, ClearTranspiler), null]);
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
        // The default context is not collectible. Verify this same runtime assembly only once.
        if (Volatile.Read(ref verifiedHarmony) is { } cached) return cached;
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
        Volatile.Write(ref verifiedHarmony, assembly);
        return assembly;
    }

    private void RemovePatch()
    {
        patchInstalled = false;
        if (autoTarget != null)
        {
            try { autoTarget.Remove(); }
            catch (Exception error) { log.Warning(error, "未能卸载 BossMod 自动选敌回调。"); }
            autoTarget = null;
        }
        if (patch is not { } current)
            return;
        try
        {
            if (current.Execute != null)
                current.Unpatch.Invoke(current.Harmony, [current.Execute, ClearTranspiler]);
        }
        finally { current.Unpatch.Invoke(current.Harmony, [current.Setter, Prefix]); }
        patch = null;
    }

    private static DynamicMethod CreateClearTranspiler(MethodBase original)
    {
        var instruction = LoadVerifiedHarmony().GetType("HarmonyLib.CodeInstruction", throwOnError: true)!;
        var instructions = typeof(IEnumerable<>).MakeGenericType(instruction);
        var method = new DynamicMethod("GuardBossModHardTargetClear", instructions, [instructions],
            typeof(BossTargetPriorityAdapter).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(BossTargetPriorityAdapter).GetMethod(nameof(RewriteHardTargetClear),
            BindingFlags.NonPublic | BindingFlags.Static)!);
        il.Emit(OpCodes.Castclass, instructions);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private static IEnumerable RewriteHardTargetClear(IEnumerable source)
    {
        var type = source.GetType().GetGenericArguments().Single();
        var opcode = type.GetField("opcode")!;
        var operand = type.GetField("operand")!;
        var makeInstruction = type.GetConstructor([typeof(OpCode), typeof(object)])!;
        var result = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        var guard = typeof(BossTargetPriorityAdapter).GetMethod(nameof(AllowHardTargetClear),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        var count = 0;
        var code = source.Cast<object>().ToArray();
        for (var index = 0; index < code.Length; index++)
        {
            var instruction = code[index];
            result.Add(instruction);
            if (!Equals(opcode.GetValue(instruction), OpCodes.Ldfld) ||
                operand.GetValue(instruction) is not FieldInfo { Name: "WantClearTarget" } clear ||
                clear.DeclaringType?.FullName != "BossMod.AIHints" || clear.FieldType != typeof(bool))
                continue;

            // Guard the condition for the direct hard-target write introduced in BossMod 7.5.8.19.
            if (index + 5 >= code.Length ||
                opcode.GetValue(code[index + 1]) is not OpCode branch ||
                (branch != OpCodes.Brfalse_S && branch != OpCodes.Brfalse) ||
                !Equals(opcode.GetValue(code[index + 5]), OpCodes.Stfld) ||
                operand.GetValue(code[index + 5]) is not FieldInfo { Name: "Target" } target ||
                target.DeclaringType?.FullName != typeof(TargetSystem).FullName)
                throw new InvalidOperationException("BossMod 的清除主目标分支与已验证的结构不一致。");
            result.Add(makeInstruction.Invoke([OpCodes.Call, guard]));
            ++count;
        }

        if (count != 1)
            throw new InvalidOperationException("找不到 BossMod 的清除主目标分支。");
        return result;
    }

    private static bool BlockMainTarget => Volatile.Read(ref suppressHardTarget) || Volatile.Read(ref suppressInPvp);
    private static bool AllowHardTargetClear(bool requested) => requested && !BlockMainTarget;

    private static bool AllowTargetWrite(nint __1)
    {
        if (!BlockMainTarget)
            return true;
        var system = TargetSystem.Instance();
        return system == null || __1 != (nint)(&system->Target);
    }

    public void Dispose()
    {
        Release();
        SetPvpSuppression(false);
        try { RemovePatch(); }
        catch (Exception error) { log.Warning(error, "未能卸载 BossMod 目标拦截回调。"); }
    }
}

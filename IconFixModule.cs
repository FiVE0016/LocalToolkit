using System.Buffers.Binary;
using System.Collections;
using System.Net;
using System.Reflection;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class IconFixModule : IDisposable
{
    private const string MirrorPrefix = "https://gh.atmoomen.top/";
    private const string OldLifestreamIconUrl = "https://raw.githubusercontent.com/NightmareXIV/MyDalamudPlugins/main/icons/lifestream.png";
    private const string LifestreamIconUrl = "https://raw.githubusercontent.com/NightmareXIV/Lifestream/main/Lifestream/images/icon.png";
    private const long AutoInterval = 300_000;

    private readonly IPluginLog log;
    private readonly IFramework framework;
    private readonly Action<bool>? saveAutomatic;
    private readonly HttpClient http = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly object gate = new();
    private readonly Dictionary<string, (int Count, long RetryAfter)> failures = new(StringComparer.Ordinal);
    private volatile bool autoEnabled;
    private long nextAutoRun = Environment.TickCount64 + 20_000;
    private Task? running;
    private volatile bool disposed;
    private string status = "尚未运行";
    private volatile string? settingsError;

    public IconFixModule(IPluginLog log, IFramework framework,
        bool autoEnabled = true, Action<bool>? saveAutomatic = null)
    {
        this.log = log;
        this.framework = framework;
        this.autoEnabled = autoEnabled;
        this.saveAutomatic = saveAutomatic;
        framework.Update += OnUpdate;
    }

    internal bool AutoEnabled => autoEnabled;
    internal string StatusText => settingsError + Volatile.Read(ref status);

    internal void ConfigureAutomatic(bool value)
    {
        if (disposed || framework.IsFrameworkUnloading)
            return;
        _ = framework.RunOnFrameworkThread(() => SetAutomatic(value));
    }

    internal void RequestNow()
    {
        if (!RunOnce(manual: true) && !disposed)
            log.Information("[图标补给] 已有一轮补给正在进行。");
    }

    private void SetAutomatic(bool value)
    {
        if (disposed)
            return;
        if (value != autoEnabled)
        {
            try
            {
                saveAutomatic?.Invoke(value);
            }
            catch (Exception ex)
            {
                settingsError = "保存自动图标补给设置失败，请查看卫月日志。";
                log.Warning(ex, "[图标补给] 保存自动补给设置失败，保持原设置。");
                return;
            }

            settingsError = null;
            autoEnabled = value;
        }

        if (value)
            nextAutoRun = Environment.TickCount64 + 5_000;
        log.Information("[图标补给] 自动补给已{State}。", value ? "开启" : "关闭");
    }

    private void OnUpdate(IFramework _)
    {
        long now = Environment.TickCount64;
        if (disposed || !autoEnabled || now < nextAutoRun)
            return;
        nextAutoRun = now + AutoInterval;
        RunOnce(manual: false);
    }

    public void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "now":
                RequestNow();
                break;
            case "on":
                ConfigureAutomatic(true);
                break;
            case "off":
                ConfigureAutomatic(false);
                break;
            case "status":
            case "":
                log.Information("[图标补给] 自动={Status}；最近状态：{Last}", AutoEnabled ? "开" : "关", StatusText);
                break;
            default:
                log.Information("[图标补给] /iconfix [now|on|off|status]");
                break;
        }
    }

    private bool RunOnce(bool manual)
    {
        lock (gate)
        {
            if (disposed || running is { IsCompleted: false })
                return false;
            var token = cancellation.Token;
            Volatile.Write(ref status, "正在补齐缺失图标……");
            running = Task.Run(() => FillIcons(manual, token), token);
            return true;
        }
    }

    private async Task FillIcons(bool manual, CancellationToken token)
    {
        try
        {
            if (PluginIconCache.Open() is not { } cache)
            {
                Volatile.Write(ref status, "卫月安装器接口尚不可用");
                return;
            }

            int repaired = 0, skipped = 0;
            var errors = new List<string>();
            foreach (var plugin in cache.GetInstalled())
            {
                token.ThrowIfCancellationRequested();
                var key = PluginIconCache.Read(plugin, "EffectiveWorkingPluginId")?.ToString();
                if (string.IsNullOrEmpty(key))
                    continue;

                var expected = cache.Get(key);

                var manifest = PluginIconCache.Read(plugin, "Manifest");
                var id = (string?)PluginIconCache.Read(manifest, "InternalName") ?? "未知插件";
                var url = (string?)PluginIconCache.Read(manifest, "IconUrl");
                var local = cache.GetLocalFile(plugin);

                if (expected.Value != null || (local == null && string.IsNullOrWhiteSpace(url)))
                {
                    failures.Remove(key);
                    skipped++;
                    continue;
                }
                if (!manual && failures.TryGetValue(key, out var failure) && failure.RetryAfter > Environment.TickCount64)
                {
                    skipped++;
                    continue;
                }

                try
                {
                    using var candidate = await LoadCandidate(cache, local, url, id, token).ConfigureAwait(false);
                    lock (gate)
                    {
                        token.ThrowIfCancellationRequested();
                        if (cache.TrySet(key, expected, candidate))
                            repaired++;
                        else
                            skipped++;
                    }
                    failures.Remove(key);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    int count = Math.Min(6, failures.GetValueOrDefault(key).Count + 1);
                    failures[key] = (count, Environment.TickCount64 + Math.Min(21_600_000, AutoInterval << count));
                    errors.Add($"{id}（{(ex is IconDownloadException ? ex.Message : DiagnosticPrivacy.Error(ex))}）");
                }
            }

            var summary = $"{(manual ? "手动" : "自动")}：补图 {repaired} 个、跳过 {skipped} 个、失败 {errors.Count} 个";
            if (errors.Count > 0)
                summary += "，" + string.Join("、", errors.Take(4));
            Volatile.Write(ref status, summary);
            if (manual || repaired > 0 || errors.Count > 0)
                log.Information("[图标补给] {Result}", summary);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Volatile.Write(ref status, "本轮异常中止，详情见日志");
            log.Warning("[图标补给] 本轮异常中止，{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    private async Task<PluginIconCache.OwnedIcon> LoadCandidate(PluginIconCache cache, FileInfo? file,
        string? source, string pluginId, CancellationToken token)
    {
        if (file != null)
        {
            try
            {
                byte[] local = await PluginIconCache.ReadLocalFile(file, token).ConfigureAwait(false);
                return await cache.Decode(local, pluginId, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && !string.IsNullOrWhiteSpace(source))
            {
                log.Verbose("[图标补给] {Plugin} 的本地图标无效，将尝试插件清单中的地址，{Error}", pluginId, DiagnosticPrivacy.Error(ex));
            }
        }

        if (string.IsNullOrWhiteSpace(source))
            throw new InvalidDataException("没有可用的图标地址");
        byte[] remote = await DownloadIcon(source, pluginId, token).ConfigureAwait(false)
            ?? throw new InvalidDataException("没有取得有效的 PNG 文件");
        return await cache.Decode(remote, pluginId, token).ConfigureAwait(false);
    }

    // Only messages generated by DownloadIcon itself are safe to display verbatim.
    private sealed class IconDownloadException(string reason) : Exception(reason);

    private async Task<byte[]?> DownloadIcon(string source, string pluginId, CancellationToken token)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var origin))
            return null;
        var candidates = new List<Uri>();
        AddSource(candidates, origin);
        if (pluginId.Equals("Lifestream", StringComparison.OrdinalIgnoreCase) &&
            source.Equals(OldLifestreamIconUrl, StringComparison.OrdinalIgnoreCase))
            AddSource(candidates, new Uri(LifestreamIconUrl));

        string? lastFailure = null;
        foreach (var candidate in candidates)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                using var response = await http.GetAsync(candidate, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    lastFailure = "HTTP 404";
                    continue;
                }

                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is > PluginIconCache.MaxIconBytes)
                {
                    lastFailure = "图标文件过大";
                    continue;
                }
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                var bytes = await PluginIconCache.ReadBounded(stream, timeout.Token).ConfigureAwait(false);
                if (PluginIconCache.IsPng(bytes))
                    return bytes;
                lastFailure = "PNG 无效或尺寸超出 512×512 像素";
            }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is (HttpRequestException or IOException or InvalidDataException or OperationCanceledException))
            {
                lastFailure = ex is HttpRequestException { StatusCode: { } code } ? $"HTTP {(int)code}" : ex.GetType().Name;
            }
        }

        if (lastFailure != null)
            throw new IconDownloadException(lastFailure);
        return null;
    }

    private static void AddSource(List<Uri> candidates, Uri source)
    {
        bool isGitHub = source.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        if (isGitHub && source.Scheme == Uri.UriSchemeHttp)
            source = new UriBuilder(source) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
        if (source.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(source.UserInfo))
            return;

        candidates.Add(source);
        // Signed URLs and other private parameters must only reach the original server.
        if (isGitHub && source.IsDefaultPort && source.Query.Length == 0 && source.Fragment.Length == 0)
            candidates.Add(new Uri(MirrorPrefix + source.AbsoluteUri));
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            cancellation.Cancel();
            if (running is { IsCompleted: false } work)
                _ = work.ContinueWith(_ => DisposeRequests(), TaskScheduler.Default);
            else
                DisposeRequests();
        }
    }

    private void DisposeRequests()
    {
        http.Dispose();
        cancellation.Dispose();
    }
}

internal sealed partial class PluginIconCache
{
    internal const int MaxIconBytes = 4 * 1024 * 1024;
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly object imageCache;
    private readonly object manager;
    private readonly object textureManager;
    private readonly object map;
    private readonly Type iconType;
    private readonly MethodInfo getLocalFile;
    private readonly MethodInfo createTexture;
    private readonly MethodInfo tryGet;
    private readonly MethodInfo tryAdd;
    private readonly MethodInfo tryUpdate;
    private readonly PropertyInfo installedPlugins;

    private PluginIconCache(object imageCache, object manager, object textureManager, object map, Type iconType,
        MethodInfo getLocalFile, MethodInfo createTexture, MethodInfo tryGet, MethodInfo tryAdd, MethodInfo tryUpdate,
        PropertyInfo installedPlugins)
    {
        this.imageCache = imageCache;
        this.manager = manager;
        this.textureManager = textureManager;
        this.map = map;
        this.iconType = iconType;
        this.getLocalFile = getLocalFile;
        this.createTexture = createTexture;
        this.tryGet = tryGet;
        this.tryAdd = tryAdd;
        this.tryUpdate = tryUpdate;
        this.installedPlugins = installedPlugins;
    }

    internal static PluginIconCache? Open()
    {
        var assembly = typeof(IDalamudPluginInterface).Assembly;
        var imageCacheType = assembly.GetType("Dalamud.Interface.Internal.Windows.PluginImageCache");
        var managerType = assembly.GetType("Dalamud.Plugin.Internal.PluginManager");
        var textureManagerType = assembly.GetType("Dalamud.Interface.Textures.Internal.TextureManager");
        if (imageCacheType == null || managerType == null || textureManagerType == null)
            return null;

        var imageCache = GetService(assembly, imageCacheType);
        var manager = GetService(assembly, managerType);
        var textureManager = GetService(assembly, textureManagerType);
        if (imageCache == null || manager == null || textureManager == null)
            return null;

        var map = imageCacheType.GetField("pluginIconMap", Members)?.GetValue(imageCache);
        var iconType = imageCacheType.GetNestedType("LoadedIcon", BindingFlags.NonPublic);
        var local = imageCacheType.GetMethod("GetPluginIconFileInfo", Members);
        var installed = managerType.GetProperty("InstalledPlugins", Members);
        var create = textureManagerType.GetMethod("CreateFromImageAsync", Members,
            [typeof(ReadOnlyMemory<byte>), typeof(string), typeof(CancellationToken)]);
        if (map == null || iconType == null || local == null || installed == null || create == null)
            return null;

        var mapType = map.GetType();
        var get = mapType.GetMethod("TryGetValue", [typeof(string), iconType.MakeByRefType()]);
        var add = mapType.GetMethod("TryAdd", [typeof(string), iconType]);
        var update = mapType.GetMethod("TryUpdate", [typeof(string), iconType, iconType]);
        return get != null && add != null && update != null
            ? new PluginIconCache(imageCache, manager, textureManager, map, iconType, local, create, get, add, update, installed)
            : null;
    }

    private static object? GetService(Assembly assembly, Type type)
    {
        var service = assembly.GetType("Dalamud.Service`1")?.MakeGenericType(type);
        var get = service?.GetMethod("GetNullable", StaticMembers);
        var parameters = get?.GetParameters();
        return parameters is { Length: 1 } && parameters[0].ParameterType.IsEnum &&
               Enum.TryParse(parameters[0].ParameterType, "None", out var mode)
            ? get!.Invoke(null, [mode])
            : null;
    }

    internal IEnumerable<object> GetInstalled() =>
        (installedPlugins.GetValue(manager) as IEnumerable ?? Array.Empty<object>()).Cast<object>().ToArray();

    internal FileInfo? GetLocalFile(object plugin) => getLocalFile.Invoke(imageCache, [plugin]) as FileInfo;

    internal static object? Read(object? source, string property) =>
        source?.GetType().GetProperty(property, Members)?.GetValue(source);

    internal (bool Exists, object? Value) Get(string key)
    {
        object?[] args = [key, null];
        bool exists = (bool)tryGet.Invoke(map, args)!;
        return (exists, args[1]);
    }

    internal bool TrySet(string key, (bool Exists, object? Value) expected, OwnedIcon candidate)
    {
        var replacement = Activator.CreateInstance(iconType, Members, null, [candidate.Texture, DateTime.Now], null)
            ?? throw new InvalidOperationException("未能创建缓存条目");
        bool updated = expected.Exists
            ? (bool)tryUpdate.Invoke(map, [key, replacement, expected.Value])!
            : (bool)tryAdd.Invoke(map, [key, replacement])!;
        if (!updated)
            return false;

        candidate.TransferToCache();
        // 卫月纹理的 Dispose 会把实际释放延后到当前绘制帧结束。
        (Read(expected.Value, "Texture") as IDalamudTextureWrap)?.Dispose();
        return true;
    }

    internal async Task<OwnedIcon> Decode(byte[] bytes, string name, CancellationToken token)
    {
        if (!IsPng(bytes))
            throw new InvalidDataException("PNG 无效或尺寸超出 512×512 像素");
        if (createTexture.Invoke(textureManager, [new ReadOnlyMemory<byte>(bytes), $"LocalToolkit.IconFix({name})", token])
            is not Task<IDalamudTextureWrap> task)
            throw new InvalidOperationException("当前卫月的纹理接口不可用");
        return new OwnedIcon(await task.ConfigureAwait(false));
    }

    internal static async Task<byte[]> ReadLocalFile(FileInfo file, CancellationToken token)
    {
        if (file.Length > MaxIconBytes)
            throw new InvalidDataException("本地图标文件过大");
        await using var stream = file.OpenRead();
        return await ReadBounded(stream, token).ConfigureAwait(false);
    }

    internal static async Task<byte[]> ReadBounded(Stream stream, CancellationToken token)
    {
        using var content = new MemoryStream();
        byte[] chunk = new byte[32 * 1024];
        int length;
        while ((length = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
        {
            if (content.Length + length > MaxIconBytes)
                throw new InvalidDataException("图标文件过大");
            content.Write(chunk, 0, length);
        }
        return content.ToArray();
    }

    internal static bool IsPng(byte[] data)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
        if (data.Length < 33 || !data.AsSpan(0, 8).SequenceEqual(signature) ||
            !data.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            return false;

        uint width = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(16, 4));
        uint height = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(20, 4));
        return width is > 0 and <= 512 && width == height;
    }

    internal sealed class OwnedIcon(IDalamudTextureWrap texture) : IDisposable
    {
        private bool owned = true;
        internal IDalamudTextureWrap Texture { get; } = texture;
        internal void TransferToCache() => owned = false;

        public void Dispose()
        {
            if (owned)
                Texture.Dispose();
        }
    }
}

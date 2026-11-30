using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit.WinMan;

internal sealed class InstallerIconRepair : IDisposable
{
    private readonly IPluginLog log;
    private readonly string reportPath;
    private readonly CancellationTokenSource cancellation = new();
    private readonly object gate = new();
    private Task? running;
    private bool disposed;
    private string status = "尚未检查安装器图标。";

    internal string Status => Volatile.Read(ref status);

    internal InstallerIconRepair(IDalamudPluginInterface pi, IPluginLog pluginLog)
    {
        log = pluginLog;
        reportPath = Path.Combine(pi.GetPluginConfigDirectory(), "installer-icon-report.json");
    }

    internal void Request()
    {
        lock (gate)
        {
            if (disposed || running is { IsCompleted: false })
                return;

            Volatile.Write(ref status, "正在重新读取本地开发插件的安装器图标……");
            var token = cancellation.Token;
            running = Task.Run(() => Repair(token), token);
        }
    }

    private async Task Repair(CancellationToken token)
    {
        var report = new Report { CapturedUtc = DateTimeOffset.UtcNow };
        try
        {
            var assembly = typeof(IDalamudPluginInterface).Assembly;
            report.LoadedAssembly = assembly.Location;
            report.LoadedVersion = assembly.GetName().Version?.ToString();
            report.LoadedModuleId = assembly.ManifestModule.ModuleVersionId.ToString();
            try
            {
                using var stream = File.OpenRead(assembly.Location);
                using var reader = new PEReader(stream);
                var metadata = reader.GetMetadataReader();
                report.DiskModuleId = metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString();
            }
            catch (Exception ex)
            {
                report.DiskModuleError = ex.Message;
            }

            var cache = PluginIconCache.Open()
                ?? throw new NotSupportedException("当前卫月版本的安装器图标接口不可用。");
            foreach (var plugin in cache.GetInstalled())
            {
                token.ThrowIfCancellationRequested();
                if (PluginIconCache.Read(plugin, "IsDev") as bool? != true || cache.GetLocalFile(plugin) is not { } file)
                    continue;

                var item = new IconReport
                {
                    InternalName = PluginIconCache.Read(plugin, "InternalName") as string ?? string.Empty,
                    IsDev = true,
                    DllPath = (PluginIconCache.Read(plugin, "DllFile") as FileInfo)?.FullName,
                    CacheKey = PluginIconCache.Read(plugin, "EffectiveWorkingPluginId")?.ToString(),
                    IconPath = file.FullName,
                    IconExists = true,
                };
                report.Icons.Add(item);
                if (item.CacheKey is not { Length: > 0 } key)
                {
                    item.Error = "无法判断安装器图标的缓存键。";
                    continue;
                }

                try
                {
                    var before = cache.Get(key);
                    item.CacheBefore = CacheState(before, out _);
                    byte[] bytes = await PluginIconCache.ReadLocalFile(file, token).ConfigureAwait(false);
                    item.IconBytes = bytes.Length;
                    item.IconSha256 = Convert.ToHexString(SHA256.HashData(bytes));
                    if (PluginIconCache.IsPng(bytes))
                    {
                        item.IconWidth = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4));
                        item.IconHeight = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4));
                    }

                    item.Requested = true;
                    using var candidate = await cache.Decode(bytes, item.InternalName, token).ConfigureAwait(false);
                    lock (gate)
                    {
                        token.ThrowIfCancellationRequested();
                        item.Refreshed = cache.TrySet(key, before, candidate);
                    }
                    if (!item.Refreshed)
                        item.Error = "读取期间缓存已更新，请再次刷新。";

                    item.CacheAfter = CacheState(cache.Get(key), out var texture);
                    if (texture != null)
                    {
                        item.TextureWidth = texture.Width;
                        item.TextureHeight = texture.Height;
                        item.TextureHandle = texture.Handle.ToString();
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    item.Error = ex is TargetInvocationException { InnerException: { } inner } ? inner.Message : ex.Message;
                }
            }

            report.Loaded = report.Icons.Count(item => item.Refreshed);
            Volatile.Write(ref status, report.Icons.Count == 0
                ? "未发现带本地图标的开发插件。"
                : $"已重新读取 {report.Loaded}/{report.Icons.Count} 个本地图标。");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            report.Error = ex.ToString();
            Volatile.Write(ref status, "安装器图标检查未完成：" + ex.Message);
        }

        try
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(reportPath, json, token).ConfigureAwait(false);
            log.Information("安装器本地图标已刷新：{Loaded}/{Found}；报告 {ReportPath}", report.Loaded, report.Icons.Count, reportPath);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            log.Warning(ex, "安装器图标诊断保存失败。");
        }
    }

    private static string CacheState((bool Exists, object? Value) entry, out IDalamudTextureWrap? texture)
    {
        texture = PluginIconCache.Read(entry.Value, "Texture") as IDalamudTextureWrap;
        if (!entry.Exists)
            return "missing";
        if (entry.Value == null)
            return "pending-or-failed";
        return texture == null ? "unknown-value" : "loaded";
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            cancellation.Cancel();
            if (running is { IsCompleted: false } work)
                _ = work.ContinueWith(_ => cancellation.Dispose(), TaskScheduler.Default);
            else
                cancellation.Dispose();
        }
    }

    private sealed class Report
    {
        public DateTimeOffset CapturedUtc { get; init; }
        public string? LoadedAssembly { get; set; }
        public string? LoadedVersion { get; set; }
        public string? LoadedModuleId { get; set; }
        public string? DiskModuleId { get; set; }
        public string? DiskModuleError { get; set; }
        public List<IconReport> Icons { get; } = [];
        public int Loaded { get; set; }
        public string? Error { get; set; }
    }

    private sealed class IconReport
    {
        public string InternalName { get; init; } = string.Empty;
        public bool IsDev { get; init; }
        public string? DllPath { get; init; }
        public string? CacheKey { get; init; }
        public string? IconPath { get; init; }
        public bool IconExists { get; init; }
        public int IconBytes { get; set; }
        public uint IconWidth { get; set; }
        public uint IconHeight { get; set; }
        public string? IconSha256 { get; set; }
        public string? CacheBefore { get; set; }
        public bool Requested { get; set; }
        public bool Refreshed { get; set; }
        public string? CacheAfter { get; set; }
        public int TextureWidth { get; set; }
        public int TextureHeight { get; set; }
        public string? TextureHandle { get; set; }
        public string? Error { get; set; }
    }
}

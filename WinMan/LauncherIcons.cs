using System.Reflection;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Internal.Types.Manifest;

namespace LocalToolkit
{
    internal sealed partial class PluginIconCache
    {
        // The unified repository installer removed the third-party flag in API 15.
        internal static MethodInfo? FindIconRequest(Type cache, Type local)
        {
            var texture = typeof(IDalamudTextureWrap).MakeByRefType();
            var timestamp = typeof(DateTime?).MakeByRefType();
            return cache.GetMethod("TryGetIcon", Members, [local, typeof(IPluginManifest), texture, timestamp]) ??
                cache.GetMethod("TryGetIcon", Members, [local, typeof(IPluginManifest), typeof(bool), texture, timestamp]);
        }

        // Hand cold misses to the installer's own asynchronous, deduplicated queue.
        // The installer retains ownership of both the cache entry and its texture.
        internal void RequestIcon(object local, IExposedPlugin plugin)
        {
            var localType = getLocalFile.GetParameters()[0].ParameterType;
            var request = FindIconRequest(imageCache.GetType(), localType);
            if (request?.ReturnType != typeof(bool) || !localType.IsInstanceOfType(local)) return;
            if (request.GetParameters().Length == 4)
                request.Invoke(imageCache, [local, plugin.Manifest, null, null]);
            else
                request.Invoke(imageCache, [local, plugin.Manifest,
                    typeof(IExposedPlugin).GetProperty("IsThirdParty")?.GetValue(plugin) is true, null, null]);
        }
    }
}

namespace LocalToolkit.WinMan
{
    // Drawing-thread state. Only read local files and decode textures off-thread.
    internal sealed class LauncherIcons : IDisposable
    {
        private sealed class Entry(object local, string key)
        {
            internal readonly object Local = local;
            internal readonly string Key = key;
            internal Task<PluginIconCache.OwnedIcon?>? LocalRead;
            internal IDalamudTextureWrap? Shared;
            internal long CheckAt;
        }

        // ExposedPlugin wrappers can change between enumerations. Manifest identity
        // distinguishes dev and installed copies even when their internal names match.
        private readonly Dictionary<object, Entry> entries = new(ReferenceEqualityComparer.Instance);
        private PluginIconCache? cache;
        private CancellationTokenSource? lifetime;
        private long retryAt;
        private bool disposed;

        internal IDalamudTextureWrap? Get(IExposedPlugin plugin)
        {
            if (disposed) return null;
            var now = Environment.TickCount64;
            if (now < retryAt) return null;
            try
            {
                if (cache == null)
                {
                    retryAt = now + 5000;
                    var source = PluginIconCache.Open();
                    if (source == null) return null;
                    foreach (var local in source.GetInstalled())
                        if (PluginIconCache.Read(local, "Manifest") is { } manifest &&
                            PluginIconCache.Read(local, "EffectiveWorkingPluginId") is Guid key && key != Guid.Empty)
                            entries[manifest] = new(local, key.ToString());
                    cache = source;
                    retryAt = 0;
                }

                if (!entries.TryGetValue(plugin.Manifest, out var icon)) return null;
                if (now >= icon.CheckAt)
                {
                    icon.CheckAt = now + 3000;
                    var current = cache.Get(icon.Key);
                    if (PluginIconCache.Read(current.Value, "Texture") is IDalamudTextureWrap original)
                    {
                        // Take our own GPU reference before caching across draw frames.
                        if (icon.Shared == null || icon.Shared.Handle.Handle != original.Handle.Handle)
                        {
                            var shared = original.CreateWrapSharingLowLevelResource();
                            icon.Shared?.Dispose();
                            icon.Shared = shared;
                        }
                        if (icon.LocalRead is { } local)
                        {
                            icon.LocalRead = null;
                            _ = ReleaseLocal(local);
                        }
                    }
                    else if (icon.LocalRead == null && icon.Shared == null)
                    {
                        lifetime ??= new();
                        var token = lifetime.Token;
                        var source = cache;
                        var name = plugin.InternalName;
                        icon.LocalRead = Task.Run(() => ReadLocal(source, icon.Local, name, token), token);
                        icon.CheckAt = now + 100;
                    }
                    else if (icon.LocalRead is not { IsCompletedSuccessfully: true, Result: not null })
                    {
                        if (!current.Exists && icon.LocalRead is not { IsCompleted: false })
                            cache.RequestIcon(icon.Local, plugin);
                        icon.CheckAt = now + 350;
                    }
                }

                return icon.Shared ?? (icon.LocalRead is { IsCompletedSuccessfully: true } read ? read.Result?.Texture : null);
            }
            catch (Exception) { return null; } // Optional installer APIs must never block opening a plugin.
        }

        private static async Task<PluginIconCache.OwnedIcon?> ReadLocal(PluginIconCache source, object local,
            string name, CancellationToken token)
        {
            try
            {
                if (source.GetLocalFile(local) is not { } file) return null;
                var bytes = await PluginIconCache.ReadLocalFile(file, token).ConfigureAwait(false);
                return await source.Decode(bytes, name, token).ConfigureAwait(false);
            }
            catch (Exception) { return null; }
        }

        private static async Task ReleaseLocal(Task<PluginIconCache.OwnedIcon?> pending)
        {
            try { (await pending.ConfigureAwait(false))?.Dispose(); }
            catch (OperationCanceledException) { }
        }

        internal void Invalidate()
        {
            lifetime?.Cancel();
            lifetime?.Dispose();
            lifetime = null;
            foreach (var entry in entries.Values)
            {
                entry.Shared?.Dispose();
                if (entry.LocalRead != null) _ = ReleaseLocal(entry.LocalRead);
            }
            entries.Clear();
            cache = null;
            retryAt = 0;
        }

        public void Dispose()
        {
            disposed = true;
            Invalidate();
        }
    }
}

using Dalamud.Plugin.Services;
using Newtonsoft.Json;

namespace LocalToolkit.WinMan;

internal sealed class WindowConfigurationStore(string path, IPluginLog log)
{
    private readonly object writeLock = new();
    private readonly string backupPath = path + ".bak";
    private bool primaryIsValid;
    public bool WasRecovered { get; private set; }

    public Configuration Load()
    {
        if (Read(path) is { } primary)
        {
            primaryIsValid = true;
            return primary;
        }
        if (Read(backupPath) is { } backup)
        {
            WasRecovered = true;
            log.Warning("窗口管理已从上一次有效备份恢复布局。");
            return backup;
        }
        return new Configuration { Version = Configuration.CurrentVersion };
    }

    internal static bool Normalize(Configuration config, out int duplicates)
    {
        duplicates = 0;
        var changed = config.Version < Configuration.CurrentVersion;
        if (changed) config.Version = Configuration.CurrentVersion;
        if (config.Groups is null)
        {
            config.Groups = [];
            return true;
        }

        changed |= config.Groups.RemoveAll(group => group is null || string.IsNullOrWhiteSpace(group.Id)) > 0;
        var ids = new HashSet<uint>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in config.Groups)
        {
            if (group.Members is null)
            {
                group.Members = [];
                changed = true;
            }
            var retained = new List<ManagedMember>(group.Members.Count);
            foreach (var member in group.Members)
            {
                if (member is null || string.IsNullOrWhiteSpace(member.NativeName))
                {
                    changed = true;
                    continue;
                }
                var key = RestoreMatch.WindowKey(member.NativeName).ToString();
                if (keys.Contains(key) || (member.WindowId != 0 && ids.Contains(member.WindowId)))
                {
                    if (group.SelectedMemberId == member.WindowId && member.WindowId != 0)
                    {
                        var survivor = retained.Find(other => RestoreMatch.WindowKey(other.NativeName).SequenceEqual(key));
                        if (survivor is not null) group.SelectedMemberId = survivor.WindowId;
                    }
                    duplicates++;
                    changed = true;
                    continue;
                }
                keys.Add(key);
                if (member.WindowId != 0) ids.Add(member.WindowId);
                if (RestoreMatch.TryGetDalamudCommand(member.NativeName, out _) && !string.IsNullOrEmpty(member.OwnerInternalName))
                {
                    member.OwnerInternalName = string.Empty;
                    changed = true;
                }
                retained.Add(member);
            }
            if (retained.Count != group.Members.Count) group.Members = retained;
            if (group.SelectedMemberId != 0 && !retained.Exists(member => member.WindowId == group.SelectedMemberId))
            {
                group.SelectedMemberId = retained.Count > 0 ? retained[0].WindowId : 0;
                changed = true;
            }
        }
        return changed;
    }

    public void Save(Configuration config)
    {
        lock (writeLock)
        {
            var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(tempPath, JsonConvert.SerializeObject(config, Formatting.Indented));
                if (File.Exists(path))
                {
                    // Preserve an unreadable primary without replacing the good backup with it.
                    var previousPath = primaryIsValid ? backupPath : path + ".corrupt-" + Guid.NewGuid().ToString("N");
                    File.Replace(tempPath, path, previousPath);
                }
                else
                {
                    File.Move(tempPath, path);
                }
                primaryIsValid = true;
            }
            catch (Exception ex)
            {
                log.Warning("保存窗口管理配置失败，{Error}", DiagnosticPrivacy.Error(ex));
            }
            finally
            {
                try { File.Delete(tempPath); }
                catch (Exception ex) { log.Debug("无法清理窗口管理临时配置，{Error}", DiagnosticPrivacy.Error(ex)); }
            }
        }
    }

    private Configuration? Read(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        try
        {
            return JsonConvert.DeserializeObject<Configuration>(File.ReadAllText(filePath))
                ?? throw new JsonSerializationException("窗口管理配置为空。");
        }
        catch (Exception ex)
        {
            log.Warning("无法读取窗口管理配置 {FileName}，{Error}", Path.GetFileName(filePath), DiagnosticPrivacy.Error(ex));
            return null;
        }
    }
}

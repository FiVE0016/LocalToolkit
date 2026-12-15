using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace LocalToolkit.WinMan;

// Daily reuses the same ImGui ID in every duty. ImGui can keep the first Begin()
// label indefinitely, so only the stable key is meaningful for this particular window.
internal sealed class DutyGuideTitle(IClientState client, IDutyState duties, IDataManager data)
{
    internal const string WindowId = "###AutoShowDutyGuide-GuideWindow";
    internal const string Fallback = "副本提示";
    private uint territory, content;
    private string current = Fallback;
    private long nextRead;

    internal static bool Matches(string name) => name.EndsWith(WindowId, StringComparison.Ordinal);

    internal static string Select(uint zone, uint rowZone, string? name)
        => zone != 0 && rowZone == zone && !string.IsNullOrWhiteSpace(name) && !name.Contains("##", StringComparison.Ordinal)
            ? name.Trim() : Fallback;

    // Called on the framework thread. The renderer only receives a string.
    internal string Read(bool changingZone)
    {
        if (changingZone || !client.IsLoggedIn)
        {
            territory = content = 0;
            nextRead = 0;
            return current = Fallback;
        }
        var now = Environment.TickCount64;
        var zone = client.TerritoryType;
        if (zone == territory && now < nextRead) return current;
        nextRead = now + 250;
        try
        {
            var live = duties.ContentFinderCondition.RowId;
            if (territory == zone && live == content && current != Fallback) return current;
            territory = zone;
            content = live;
            var sheet = data.GetExcelSheet<ContentFinderCondition>();
            var row = live == 0 ? null : sheet.GetRowOrDefault(live);
            // The active duty can lag a territory change. Cross-check the reverse
            // link before using its name, then try the territory's default duty.
            if (row == null || row.Value.TerritoryType.RowId != zone)
            {
                var mapped = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(zone)?.ContentFinderCondition.RowId ?? 0;
                row = mapped == 0 ? null : sheet.GetRowOrDefault(mapped);
            }
            current = row is { } entry ? Select(zone, entry.TerritoryType.RowId, entry.Name.ExtractText()) : Fallback;
            if (current == Fallback) nextRead = now + 1500;
            return current;
        }
        catch (Exception)
        {
            // Game data may be unavailable briefly at login or during a reload.
            nextRead = now + 1500;
            return current = Fallback;
        }
    }
}

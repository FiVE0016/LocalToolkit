using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static class MarketPricePopup
{
    private const int Limit = MarketPrices.Limit;

    // Cache formatted amounts for the current rows only. Widths are measured
    // in the active font on each draw so a DPI or font change takes effect at once.
    private static readonly (int Price, int Quantity, string Unit, string Stack)[] labels =
        new (int, int, string, string)[2 * Limit];

    internal static void Draw(Vector2 position, Vector2 size, MarketResult first, MarketResult? highQuality)
    {
        const string title = "国服最低单价", normal = "普通品质 NQ", high = "优质品质 HQ";
        var split = highQuality != null;
        var viewport = ImGui.GetMainViewport();
        var em = ImGui.GetFontSize();
        var world = 0f;
        var stack = 0f;
        var price = 0f;
        var showHq = false;
        var titleWidth = ImGui.CalcTextSize(title).X;
        var minWidth = split ? titleWidth + em + MathF.Max(ImGui.CalcTextSize(normal).X, ImGui.CalcTextSize(high).X)
            : titleWidth;
        for (var section = 0; section < (split ? 2 : 1); ++section)
        {
            var result = section == 0 ? first : highQuality!;
            if (result.Listings.Length == 0)
                minWidth = MathF.Max(minWidth, ImGui.CalcTextSize(result.Message ?? "暂无在售记录").X);
            for (var i = 0; i < Math.Min(Limit, result.Listings.Length); ++i)
            {
                ref readonly var row = ref result.Listings[i];
                ref var label = ref labels[section * Limit + i];
                if (label.Price != row.Price || label.Quantity != row.Quantity || label.Unit == null)
                    label = (row.Price, row.Quantity, row.Price.ToString("N0", CultureInfo.InvariantCulture) + " G", $"×{row.Quantity}");
                world = MathF.Max(world, ImGui.CalcTextSize(row.World).X);
                price = MathF.Max(price, ImGui.CalcTextSize(label.Unit).X);
                stack = MathF.Max(stack, ImGui.CalcTextSize(label.Stack).X);
                showHq |= !split && row.Hq;
            }
        }

        var rows = Math.Clamp(first.Listings.Length, 1, Limit);
        var hqRows = highQuality == null ? 0 : Math.Clamp(highQuality.Listings.Length, 1, Limit);
        var pointer = ImGui.GetMousePos();
        // Preserve both groups, first by reducing whitespace, then by allowing
        // two columns on very short displays.
        for (var mode = 0; mode < (split ? 3 : 2); ++mode)
        {
            var padding = (mode == 0 ? .65f : .38f) * em;
            var hq = showHq ? ImGui.CalcTextSize("HQ").X + padding : 0;
            var content = MathF.Max(minWidth, world + hq + stack + price + padding * 3);
            if (mode == 0) content = MathF.Max(content, 12 * em);
            var column = MathF.Ceiling(content + padding * 2);
            var header = (mode == 0 ? 1.75f : 1.35f) * em;
            var line = (mode == 0 ? 1.4f : 1.1f) * em;
            var inset = (mode == 0 ? .25f : .12f) * em;
            var top = header + 2 * inset;
            var firstHeight = MathF.Ceiling(top + rows * line);
            var secondHeight = split ? MathF.Ceiling(top + hqRows * line) : 0f;
            var across = mode == 2;
            var card = across ? new Vector2(2 * column, MathF.Max(firstHeight, secondHeight)) :
                new Vector2(column, firstHeight + secondHeight);
            if (!MarketPlacement.TryPlace(viewport.WorkPos, viewport.WorkSize, position, size, card, pointer, em, out var p))
                continue;

            // No windows, hit boxes, tooltip stack or focus changes.
            var draw = ImGui.GetForegroundDrawList(viewport);
            const uint text = 0xFFFEF4ED, muted = 0xFFBFB2A6, gold = 0xFF8ED7FF, mint = 0xFFD6EFA0, rule = 0x6E978066;
            var end = p + card;
            var round = em * .38f;
            draw.AddRectFilled(p + new Vector2(1, 2), end + new Vector2(1, 2), 0x50000000, round);
            draw.AddRectFilled(p, end, 0xF4251D16, round);
            draw.AddRect(p, end, 0x82695947, round);
            if (across) draw.AddLine(new(p.X + column, p.Y + inset), new(p.X + column, end.Y - inset), rule);
            for (var section = 0; section < (split ? 2 : 1); ++section)
            {
                var result = section == 0 ? first : highQuality!;
                var left = p.X + padding + (across ? section * column : 0);
                var right = left + column - padding * 2;
                var y = p.Y + (across ? 0 : section * firstHeight);
                var titleY = y + (header - em) * .5f;
                if (split)
                {
                    draw.AddText(new(left, titleY), section == 0 ? mint : gold, section == 0 ? normal : high);
                    draw.AddText(new(right - titleWidth, titleY), muted, title);
                }
                else draw.AddText(new(left, titleY), mint, title);
                y += header;
                draw.AddLine(new(left, y), new(right, y), rule);
                y += inset + (line - em) * .5f;
                if (result.Listings.Length == 0)
                    draw.AddText(new(left, y), muted, result.Message ?? "暂无在售记录");
                for (var i = 0; i < Math.Min(Limit, result.Listings.Length); ++i, y += line)
                {
                    ref readonly var row = ref result.Listings[i];
                    ref readonly var label = ref labels[section * Limit + i];
                    draw.AddText(new(left, y), text, row.World);
                    if (showHq && row.Hq) draw.AddText(new(left + world + padding, y), mint, "HQ");
                    draw.AddText(new(left + world + padding + hq + stack - ImGui.CalcTextSize(label.Stack).X, y),
                        muted, label.Stack);
                    draw.AddText(new(right - ImGui.CalcTextSize(label.Unit).X, y), i == 0 ? gold : text, label.Unit);
                }
            }
            return;
        }
    }
}

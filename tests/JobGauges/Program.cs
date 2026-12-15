using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using static LocalToolkit.JobGaugeOrder;
using Panel = LocalToolkit.QuickPanelOrder;

var checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    checks++;
}

Check(Names.Distinct().Count() == Names.Length && Names.Length > 0, "Unique gauge names");
if (args.Length > 0)
{
    using var file = File.OpenRead(Path.Combine(args[0], "FFXIVClientStructs.dll"));
    using var pe = new PEReader(file);
    var metadata = pe.GetMetadataReader();
    var names = metadata.TypeDefinitions
        .Select(t => metadata.GetString(metadata.GetTypeDefinition(t).Name))
        .Where(n => n.StartsWith("AddonJobHud", StringComparison.Ordinal) && char.IsAsciiDigit(n[^1]))
        .Select(n => n["Addon".Length..]).ToHashSet(StringComparer.Ordinal);
    Check(names.SetEquals(Names), "JobHud coverage differs from local FFXIVClientStructs");
}
var left = new Unit(100, 1);
var first = new Unit(200, 2);
var second = new Unit(300, 3);
var right = new Unit(400, 4);
var hud = new Unit(500, 5);

Check(TryBackLayer(4, 4, out var back) && back == 0, "Zero-based depth");
Check(TryBackLayer(4, 5, out back) && back == 1, "One-based depth");
Check(!TryBackLayer(4, 2, out _) && !TryBackLayer(-1, 0, out _), "Unknown layer mapping");
Check(BehindUi(0, [], 0) == new Place(0, default, default), "Empty layer");
Check(BehindUi(0, [hud], 0) == new Place(0, default, hud), "Place before HUD");
Check(BehindUi(0, [first, hud], 1) == new Place(0, first, hud), "Keep first gauge behind sibling");
Check(BehindUi(0, [first], 1) == new Place(0, first, default), "Gauges only");

var savedFirst = Original(4, [left, first, second, right], 1);
var savedSecond = Original(4, [left, second, right], 1);
Check(savedSecond == new Place(4, left, right), "Undo second gauge first");
Check(savedFirst == new Place(4, left, second), "Then undo first gauge");
Check(savedFirst.PreviousId([left, second, right]) == left.Id &&
      savedFirst.NextId([left, second, right]) == second.Id, "Both neighbors still present");
Check(savedFirst.PreviousId([new Unit(999, left.Id), second]) == 0, "Recycled ID");
Check(savedFirst.NextId([left, new Unit(second.Address, 999)]) == 0, "Recycled address");
Check(savedFirst.NextId([left, right]) == 0, "Closed neighbor");

Check(Decide(0, 1, 2, true) == Decision.AlreadyBehind, "Idempotent recheck");
Check(Decide(0, 0, 1, false) == Decision.AlreadyBehind, "No claim over native order");
Check(Decide(4, 0, 1, false) == Decision.Move, "New gauge or new instance");
Check(Decide(0, 2, 1, true) == Decision.Move, "New sibling ahead of gauge");
Check(Decide(4, 0, 1, true) == Decision.LeaveAlone, "Another owner changed depth");

Check(Panel.AddonName == "QuickPanel" && Panel.MatchesName("QuickPanel\0stale"u8), "Native QuickPanel identity");
Check(!Panel.MatchesName("QuickPanelSetting\0"u8) && !Panel.MatchesName("_ActionBar\0"u8) &&
    !Panel.MatchesName("_ActionCross\0"u8) && !Panel.MatchesName("_QuickPanel\0"u8), "Exclude panel settings and hotbars");
Check(Panel.Normal == 4 && Panel.Raised == 5, "Panel uses the two agreed layers only");
Check(Panel.CanRaise(4, 4, true, false, true, true), "Stable root panel beside chat can be raised once");
Check(!Panel.CanRaise(4, null, true, false, true, true), "No layer change without chat evidence");
Check(!Panel.CanRaise(4, 5, true, false, true, true) && !Panel.CanRaise(3, 3, true, false, true, true),
    "Both panel and chat must be on the normal layer");
Check(!Panel.CanRaise(5, 4, true, false, true, true) && !Panel.CanRaise(12, 4, true, false, true, true),
    "No repeated elevation or changes to other layers");
Check(!Panel.CanRaise(4, 4, false, false, true, true), "Never move a child panel");
Check(!Panel.CanRaise(4, 4, true, true, true, true), "Never retry even if the last request left the panel at depth 4");
Check(!Panel.CanRaise(4, 4, true, false, false, true), "Wait for stable observations");
Check(!Panel.CanRaise(4, 4, true, false, true, false), "No space in destination layer");

var panel = new Unit(600, 6);
Check(Panel.CanRestore(panel, panel, 5, true, true), "Restore the owned panel on the raised layer");
Check(!Panel.CanRestore(panel, null, 5, true, true), "No claim on a natively raised panel");
Check(!Panel.CanRestore(new Unit(0, 6), new Unit(0, 6), 5, true, true) &&
    !Panel.CanRestore(new Unit(600, 0), new Unit(600, 0), 5, true, true), "Cannot own an invalid identity");
Check(!Panel.CanRestore(new Unit(601, panel.Id), panel, 5, true, true), "Recycled panel ID");
Check(!Panel.CanRestore(new Unit(panel.Address, 7), panel, 5, true, true), "Recycled panel address");
Check(!Panel.CanRestore(panel, panel, 4, true, true) && !Panel.CanRestore(panel, panel, 6, true, true),
    "Skip restoration after a third-party layer change");
Check(!Panel.CanRestore(panel, panel, 5, false, true) && !Panel.CanRestore(panel, panel, 5, true, false),
    "Skip restoration for child windows or a full destination");

Check(Panel.Above(5, 150, 4, 149), "Both depth and observed draw order place the panel above chat");
Check(!Panel.Above(4, 150, 4, 149) && !Panel.Above(3, 150, 4, 149), "Draw order alone is insufficient");
Check(!Panel.Above(5, 149, 4, 149) && !Panel.Above(5, 148, 4, 149), "Depth alone is insufficient");
Check(!Panel.Above(5, 150, 4, 0) && !Panel.Above(5, 0, 4, 149), "Ignore uninitialized draw order");
Check(!Panel.Above(5, ushort.MaxValue, 4, 149) && !Panel.Above(5, 150, 4, ushort.MaxValue),
    "Reject the invalid draw-order sentinel");
Check(Panel.Above(5, 65534, 4, 1), "Valid draw values at both boundaries");
#if TEST_NATIVE_LAYERS
NativeLayerTests.Run(Check);
#endif
Console.WriteLine($"Passed {checks} ordering checks for {Names.Length} native gauge names and QuickPanel.");

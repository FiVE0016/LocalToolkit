using System.Reflection;
using System.Runtime.Loader;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using GameAction = Lumina.Excel.Sheets.Action;

if (args.Length != 3) throw new ArgumentException("Expected <hooks-directory> <sqpack-directory> <LocalToolkit.dll>");
var paths = args.Select(Path.GetFullPath).ToArray();
var context = AssemblyLoadContext.Default;
context.Resolving += (loader, name) =>
{
    var path = Path.Combine(paths[0], name.Name + ".dll");
    return File.Exists(path) ? loader.LoadFromAssemblyPath(path) : null;
};

// Call only pure classification methods. Do not construct the plugin or an ActionManager.
var kit = context.LoadFromAssemblyPath(paths[2]);
const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
var basicAttack = kit.GetType("LocalToolkit.PvpTargetPolicy", true)!
    .GetMethod("BasicAttack", Static, [typeof(uint)])!.CreateDelegate<Func<uint, uint>>();
var offensiveSelf = kit.GetType("LocalToolkit.PvpTargetPolicy", true)!
    .GetMethod("OffensiveSelf", Static, [typeof(uint)])!.CreateDelegate<Func<uint, bool>>();
var isHostile = kit.GetType("LocalToolkit.PvpCombatModule", true)!
    .GetMethod("IsHostile", Static, [typeof(GameAction), typeof(uint), typeof(bool)])!
    .CreateDelegate<Func<GameAction, uint, bool, bool>>();
var matchesRole = kit.GetType("LocalToolkit.PvpCombatModule", true)!
    .GetMethod("MatchesRole", Static, [typeof(ClassJobCategory), typeof(uint)])!
    .CreateDelegate<Func<ClassJobCategory, uint, bool>>();
var focusAction = kit.GetType("LocalToolkit.PvpCombatModule", true)!
    .GetMethod("FocusAction", Static, [typeof(GameAction)])!.CreateDelegate<Func<GameAction, bool>>();
var abilities = kit.GetType("LocalToolkit.PvpAbilityPolicy", true)!;
T Ability<T>(string name) where T : Delegate => abilities.GetMethod(name, Static)!.CreateDelegate<T>();
uint Constant(string name) => (uint)abilities.GetField(name, Static)!.GetRawConstantValue()!;
var needsPurify = Ability<PurifyCheck>("NeedsPurify");
var canGuard = Ability<GuardCheck>("CanGuard");
var canHeal = Ability<Func<uint, uint, uint, int, bool>>("CanHeal");
var defense = Ability<DefenseChoice>("JobDefense");
var boost = Ability<ToolCheck>("BoostTool");
var roleSelf = Ability<Func<uint, uint, uint, bool>>("RoleSelf");
var roleAttack = Ability<Func<uint, uint, uint, double, bool>>("RoleAttack");

using var game = new GameData(paths[1], new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
var actions = game.Excel.GetSheet<GameAction>();
var statuses = game.Excel.GetSheet<Status>();
var jobs = game.Excel.GetSheet<ClassJob>().Where(job => job.PvPActionSortRow != 0).ToArray();
var menus = game.Excel.GetSubrowSheet<PvPActionSort>();
var pvp = actions.Where(row => row.IsPvP).ToArray();
var checks = 0;
CheckRotationRanges();
PartySupportDataTests.Run(kit, actions, statuses, game.Excel.GetSheet<ContentFinderCondition>(), Check);
var attackCircle = kit.GetType("LocalToolkit.WrathTankTargetAdapter", true)!
    .GetMethod("IsOffensiveCircle", Static)!.CreateDelegate<Func<GameAction, bool>>();
foreach (uint id in new uint[] { 7381, 41, 3621, 16141, 139, 24297, 25866, 3639 })
    Check(attackCircle(actions.GetRow(id)), $"HP floor checks offensive circle {id}");
foreach (uint id in new uint[] { 7535, 124, 133, 16160, 188, 11406, 18318, 23272, 7439 })
    Check(!attackCircle(actions.GetRow(id)), $"HP floor preserves healing, mitigation or support {id}");
Check(actions.GetRow(7533) is { IsPvP: false, CanTargetHostile: true, AttackType.RowId: 0 } provoke &&
    provoke.Name.ExtractText() == "挑衅", "non-damaging PvE Provoke");
void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException("FAIL " + label);
    checks++;
}

Check(jobs.Length >= 21, "missing PvP jobs");
var impactType = kit.GetType("LocalToolkit.PvpGuardImpact", true)!;
var costly = impactType.GetMethod("Reserve", Static)!.CreateDelegate<Func<uint, bool>>();
var reportable = impactType.GetMethod("Valuable", Static)!.CreateDelegate<Func<uint, bool>>();
var piercesGuard = kit.GetType("LocalToolkit.PvpMitigation", true)!.GetMethod("PiercesGuard", Static)!
    .CreateDelegate<Func<uint, bool>>();
var guardDescriptions = game.Excel.GetSheet<ActionTransient>();
var piercingCount = 0;
foreach (var row in pvp)
{
    var description = guardDescriptions.GetRowOrDefault(row.RowId)?.Description.ExtractText() ?? "";
    var wholeAction = description.Contains("该技能不受防御的效果影响", StringComparison.Ordinal);
    Check(piercesGuard(row.RowId) == wholeAction, $"CN whole-action Guard piercing {row.RowId}");
    if (!wholeAction) continue;
    ++piercingCount;
    Check(!costly(row.RowId), $"No Guard history required for {row.RowId}");
}
Check(piercingCount == 20, "Check the CN piercing action list for game changes");
var classified = actions.Where(row => costly(row.RowId) || reportable(row.RowId)).ToArray();
Check(classified.Length >= 157 && classified.All(row => row.IsPvP), "Only CN PvP actions enter burst screening");
foreach (var job in jobs)
    Check(!costly(basicAttack(job.RowId)) && classified.Any(row => row.ClassJob.RowId == job.RowId),
        $"Guard checks cover {job.RowId} and leave its ordinary opener available");
Check(actions.GetRow(29054) is { IsPvP: true, Recast100ms: 300 } &&
    actions.GetRow(29054).Name.ExtractText() == "防御", "Guard recast is 30 seconds");
Check(statuses.GetRow(3206).Name.ExtractText() == "斩首令" && statuses.GetRow(1323).Name.ExtractText() == "野火",
    "Detonations use the victim's mark from the caster");
HotbarIconTests.Run(kit, Check);
var guarded = kit.GetType("LocalToolkit.PvpGuardPolicy", true)!;
var skipGuarded = guarded.GetMethod("Skip", Static)!.CreateDelegate<GuardedEnemyCheck>();
var guardExceptions = new Dictionary<uint, string> {
    [29083] = "原初的怒号", [29485] = "陨石冲击", [43245] = "全力挥打",
    [29432] = "行列舞", [29553] = "暗夜游魂"
};
foreach (var (id, name) in guardExceptions)
    Check(actions.GetRow(id).IsPvP && actions.GetRow(id).Name.ExtractText() == name, $"guard exception {id}");
foreach (var (effect, name) in new[] { (3054u, "防御"), (3673u, "弱化防御") })
{
    Check(statuses.GetRow(effect).Name.ExtractText() == name, $"guard effect {effect}");
    var sample = new[] { effect };
    foreach (var row in pvp)
    {
        Check(skipGuarded(true, row.RowId, 60000, 60000, 0, sample, [], 431, false) != guardExceptions.ContainsKey(row.RowId),
            $"guard eligibility for resolved CN action {row.RowId}");
        Check(!skipGuarded(false, row.RowId, 60000, 60000, 0, sample, [], 431, false), $"disabled filtering for CN action {row.RowId}");
    }
}
var needsSync = kit.GetType("LocalToolkit.PvpWrathMode", true)!.GetMethod("ShouldRefresh", Static)!
    .CreateDelegate<Func<bool?, bool, uint, uint, int, bool>>();
Check(needsSync(false, true, 31, 31, 2) && needsSync(true, false, 31, 31, 0) &&
    needsSync(null, true, 0, 31, 0) && needsSync(true, true, 31, 21, 0) &&
    !needsSync(true, true, 31, 31, 0) && !needsSync(null, false, 0, 31, 0) &&
    needsSync(true, true, 21, 21, 1), "job, entry, exit, hot reload, steady state and stale cache repair");
Check(actions.GetRow(2866) is { IsPvP: false, Icon: 3001, ClassJob.RowId: 31 } &&
    !pvp.Any(a => a.Icon == 3001) && actions.GetRow(29402) is { IsPvP: true, Icon: 9630, ClassJob.RowId: 31 } &&
    actions.GetRow(16498) is { IsPvP: false, Icon: 3043 } && actions.GetRow(29405) is { IsPvP: true, Icon: 9394 },
    "CN Split Shot, Blast Charge and the two Drills use action row flags, never pixel similarity");
foreach (var id in new uint[] { 29402, 41468, 29405, 29407, 29415, 29074, 29075, 29076 })
    Check(focusAction(actions.GetRow(id)), $"PvP single target focus {id}");
foreach (var id in new uint[] { 0, 7481, 29054, 29711, 29080, 29736, 41433, 41469, 29406, 29084 })
    Check(!focusAction(actions.GetRow(id)), $"do not count PvE, area attacks or support for focus {id}");
static bool SelfAbility(GameAction a) => a.IsPvP && a.ActionCategory.RowId == 4 && a.CanTargetSelf &&
    !a.CanTargetHostile && !a.TargetArea && !a.AffectsPosition && a.DeadTargetBehaviour == 0;

(string Field, uint Id, string Name, int Cost, int Recast)[] common =
[
    ("Guard", 29054, "防御", 0, 300),
    ("Purify", 29056, "净化", 2000, 40),
    ("Recuperate", 29711, "自愈", 2000, 10),
    ("Sprint", 29057, "冲刺", 0, 15),
    ("Elixir", 29055, "军用圣灵药", 0, 50),
];
foreach (var (field, id, name, cost, recast) in common)
{
    var a = actions.GetRow(id);
    Check(Constant(field) == id && a.Name.ExtractText() == name && SelfAbility(a) &&
          a.ClassJob.RowId == 0 && a.ClassJobCategory.RowId == 85 && !a.IsRoleAction &&
          !a.CanTargetParty && a.Range == 0 && a.EffectRange == 0 && a.Recast100ms == recast &&
          a.PrimaryCostType == (cost == 0 ? 0 : 51) && a.PrimaryCostValue == cost, field);
}
var healCost = (uint)actions.GetRow(Constant("Recuperate")).PrimaryCostValue;
Check(actions.GetRow(Constant("Elixir")).Cast100ms == 45, "Elixir casts for 4.5s");
var npcNames = game.Excel.GetSheet<BNpcName>();
foreach (var (id, name) in new[] { (11350u, "战术水晶"), (541u, "木人"), (6091u, "景山"),
    (11353u, "黑陆行鸟的羽毛"), (12317u, "机关榻榻米"), (12278u, "机关保镖"), (12279u, "机关阴阳师") })
    Check(npcNames.GetRow(id).Singular.ExtractText() == name, $"Elixir field object {id} {name}");
Check(canHeal(10000, 60000, healCost, 50) && !canHeal(10000, 60000, healCost - 1, 50), "Recuperate MP");
var purifyCost = (uint)actions.GetRow(Constant("Purify")).PrimaryCostValue;
void StatusRow(uint id, string name, int category)
{
    var s = statuses.GetRow(id);
    Check(s.Name.ExtractText() == name && s.StatusCategory == category, $"status {id} {name}");
}
StatusRow(3248, "活性", 1);
StatusRow(3024, "诱惑", 2);
StatusRow(1342, "冲刺", 1);
foreach (var id in new uint[] { 2996, 2997, 3125, 4385 }) StatusRow(id, "极速冲刺", 1);
StatusRow(Constant("SpeedStarBuff"), "速度之星", 1);
Check(actions.GetRow(Constant("SpeedStar")).Name.ExtractText() == "速度之星", "role haste");
var zones = game.Excel.GetSheet<Lumina.Excel.Sheets.TerritoryType>();
var iconMap = (uint)kit.GetType("LocalToolkit.PvpIconFilter", true)!.GetField("SealRock", Static)!.GetRawConstantValue()!;
Check(zones.GetRow(iconMap).PlaceName.Value.Name.ExtractText() == "尘封秘岩", "Seal Rock icon scope in CN");
foreach (var id in new uint[] { 376, 431, 554, 729, 791, 888, 1273, 1313 })
    Check(zones.GetRow(id) is { IsPvpZone: true, TerritoryIntendedUse.RowId: 18 or 39 }, $"large-scale PvP {id}");
Check(zones.GetRow(1116).TerritoryIntendedUse.RowId is not (18 or 39), "exclude Clockwork Castletown");
foreach (var (id, name) in new[] { (1343u, "眩晕"), (1347u, "沉默"), (3219u, "冻结"), (3085u, "自然的奇迹") })
{
    StatusRow(id, name, 2);
    Check(needsPurify(purifyCost, [id]) && !needsPurify(purifyCost - 1, [id]) &&
          !needsPurify(purifyCost, [id, 3248]), $"Purify {id}");
}
// Purify can remove Heavy and Bind, but the automatic policy reserves MP for action locks.
StatusRow(1344, "加重", 2);
StatusRow(1345, "止步", 2);
Check(!needsPurify(purifyCost, [1344, 1345]), "movement restrictions alone");
Check(canGuard(10000, 60000, 25, []), "Guard available");
foreach (var (id, name) in new[] { (3021u, "无法防御"), (3054u, "防御"), (3673u, "弱化防御") })
{
    StatusRow(id, name, id == 3021 ? 2 : 1);
    Check(!canGuard(10000, 60000, 25, [id]), $"Guard blocked by {id}");
}

var defenses = new Dictionary<uint, uint>
{
    [19] = 29067, [20] = 29482, [24] = 29227, [27] = 29670, [32] = 29093, [34] = 29533,
    [35] = 41496, [37] = 41443, [38] = 29429, [39] = 29552, [42] = 39211,
};
StatusRow(1240, "必杀剑·地天", 1);
StatusRow(3171, "金刚神髓", 1);
Check(defense(34, 30000, 60000, 0, [1240], 0) == 0, "Samurai buff already active");
var reply = actions.GetRow(defense(20, 60000, 60000, 0, [3171], 1));
Check(reply.RowId == 29483 && reply.ClassJob.RowId == 20 && SelfAbility(reply) &&
      reply.Range == 0 && reply.EffectRange == 6, "Monk follow-up");
StatusRow(3158, "分析", 1);
StatusRow(3149, "过热", 1);
StatusRow(2018, "野火", 1);
foreach (var (id, ready, name) in new[] { (29405u, 3150u, "钻头启动"), (29407u, 3152u, "空气锚启动") })
{
    StatusRow(ready, name, 1);
    var tool = actions.GetRow(id);
    Check(tool.Range == 25 && isHostile(tool, 31, true) && boost(id, [ready]) && !boost(id, []) &&
          !boost(id, [ready, 3158]) && !boost(id, [ready, 3149]) && !boost(id, [ready, 2018]), $"tool {id}");
}
var analysis = actions.GetRow(29414);
Check(SelfAbility(analysis) && analysis.ClassJob.RowId == 31 && offensiveSelf(analysis.RowId), "Analysis");

var machinistMenu = menus.GetRow(jobs.Single(j => j.RowId == 31).PvPActionSortRow)
    .Where(entry => entry.ActionType == 1).Select(entry => entry.Action.RowId).ToHashSet();
Check(basicAttack(31) == 29402 && actions.GetRow(29402).Cast100ms == 15, "Machinist basic cast");
Check(basicAttack(27) == 29664 && actions.GetRow(29667).AffectsPosition &&
    !isHostile(actions.GetRow(29667), 27, true) && isHostile(actions.GetRow(29667), 27, false),
    "SMN dash manual, ranged opener");
foreach (var (id, range, effect, group) in new[] { (29669u, 25, 10, 8), (29671u, 8, 8, 4) })
{
    var row = actions.GetRow(id);
    Check(isHostile(row, 27, true) && row.Range == range && row.EffectRange == effect &&
          row.ActionCategory.RowId == 2 && row.CooldownGroup == group && row.AdditionalCooldownGroup == 58,
        $"SMN ranged substitution {id}");
}
foreach (var id in new uint[] { 29664, 29665, 29666, 41482, 41483, 41484, 41485 })
{
    var row = actions.GetRow(id);
    Check(isHostile(row, 27, true) && row.Range == 25 && row.EffectRange == (id is 41482 or 41484 or 41485 ? 5 : 0),
        $"SMN player spell {id}");
}
foreach (var id in new uint[] {29673, 29675, 29676, 29678, 29680, 29681, 43252})
    Check(!isHostile(actions.GetRow(id), 27, true), $"ground and pet actions never enter single-target routing {id}");
var summonerGround = kit.GetType("LocalToolkit.PvpCombatModule", true)!
    .GetMethod("SummonerGroundRow", Static, [typeof(GameAction)])!.CreateDelegate<Func<GameAction, bool>>();
foreach (var row in pvp)
    Check(summonerGround(row) == (row.RowId is 29673 or 29678 or 43252), $"SMN ground whitelist {row.RowId}");
foreach (var id in new uint[] {29673, 29678, 43252})
    Check(summonerGround(actions.GetRow(id)) && actions.GetRow(id).CooldownGroup == (id == 43252 ? 26 : 6),
        $"CN SMN ground action {id}");
Check(statuses.GetRow(3228).Name.ExtractText() == "龙神附体" && statuses.GetRow(3229).Name.ExtractText() == "不死鸟附体" &&
    statuses.GetRow(3230).Name.ExtractText() == "不死鸟之翼" && statuses.GetRow(4492).Name.ExtractText().Contains("彗星"),
    "SMN summon and role statuses");
Check(zones.GetRow(1357).IsPvpZone && zones.GetRow(1357).TerritoryIntendedUse.RowId is not (18 or 39),
    "Archeia Harmonias supports summons, not Comet");
Check(statuses.GetRow(4399).Name.ExtractText() == "毁绝预备", "SMN Further Ruin status");
Check(!actions.GetRow(29402).NeedToFaceTarget && actions.GetRow(41468).NeedToFaceTarget &&
    actions.GetRow(41469).NeedToFaceTarget && actions.GetRow(29405).NeedToFaceTarget, "MCH directional probes");
// Transformed buttons can be used even when IsPlayerAction is false. The menu
// also lists the turret's own attack, so menu membership alone is insufficient.
(uint Id, string Name, uint Category, int Range, int Radius, int Shape, int Recast, bool Transformed)[] mchAttacks =
[
    (29402, "蓄力冲击", 3, 25, 0, 1, 25, false),
    (41468, "烈焰弹", 3, 25, 0, 1, 15, true),
    (29404, "霰弹枪", 3, 12, 12, 3, 160, false),
    (29405, "钻头", 3, 25, 0, 1, 100, false),
    (29406, "毒菌冲击", 3, 12, 12, 3, 100, true),
    (29407, "空气锚", 3, 25, 0, 1, 100, true),
    (29408, "回转飞锯", 3, 25, 25, 4, 100, true),
    (41469, "全金属爆发", 3, 25, 5, 2, 300, false),
    (29409, "野火", 4, 25, 0, 1, 240, false),
    (29415, "魔弹射手", 15, 50, 0, 1, 100, false),
];
foreach (var (id, name, category, range, radius, shape, recast, transformed) in mchAttacks)
{
    var a = actions.GetRow(id);
    Check(machinistMenu.Contains(id) && a.Name.ExtractText() == name && a.ClassJob.RowId == 31 &&
          a.ActionCategory.RowId == category && a.IsPlayerAction == !transformed &&
          a.Range == range && a.EffectRange == radius && a.CastType == shape && a.Recast100ms == recast &&
          isHostile(a, 31, false) && !a.AffectsPosition && !offensiveSelf(id), $"Machinist attack {id}");
    if (id is >= 29405 and <= 29408)
        Check(a.MaxCharges == 2 && a.CooldownGroup == actions.GetRow(29405).CooldownGroup &&
              a.AdditionalCooldownGroup == actions.GetRow(29402).CooldownGroup, $"Machinist tool charges {id}");
}
var turret = actions.GetRow(29412);
Check(game.Excel.GetSheet<Knockback>().GetRow(1) is { Distance: 10, Direction: 0 },
      "Scattergun push travels 10 away from source");
Check(machinistMenu.Contains(turret.RowId) && turret.Name.ExtractText() == "象式浮空炮塔" &&
      turret.ClassJob.RowId == 31 && turret.IsPvP && turret.IsPlayerAction && turret.ActionCategory.RowId == 4 &&
      turret.TargetArea && !turret.CanTargetSelf && !turret.CanTargetHostile && turret.CastType == 7 &&
      turret.Range == 25 && turret.EffectRange == 5 && turret.Recast100ms == 300 &&
      !isHostile(turret, 31, false) && !offensiveSelf(turret.RowId), "Machinist ground turret");
var cannon = actions.GetRow(29413);
Check(machinistMenu.Contains(cannon.RowId) && cannon.Name.ExtractText() == "以太炮" &&
      cannon.ClassJob.RowId != 31 && !cannon.IsPlayerAction && SelfAbility(cannon) &&
      cannon.Range == 0 && cannon.EffectRange == 5 && !offensiveSelf(cannon.RowId), "Turret-only action");
Check(machinistMenu.Contains(29414) && analysis.MaxCharges == 2 && analysis.Recast100ms == 200,
      "Machinist Analysis charges");
var detonate = actions.GetRow(41470);
Check(machinistMenu.Contains(detonate.RowId) && detonate.Name.ExtractText() == "起爆" &&
      detonate.ClassJob.RowId == 31 && !detonate.IsPlayerAction && SelfAbility(detonate) &&
      detonate.Range == 0 && detonate.Recast100ms == 10, "Machinist Wildfire follow-up");
Check(!machinistMenu.Contains(29403) && actions.GetRow(29403).IsPlayerAction, "Legacy Heat Blast is not in the menu");
foreach (var id in new uint[] { 29410, 29411 })
{
    var a = actions.GetRow(id);
    Check(!machinistMenu.Contains(id) && !a.IsPlayerAction && a.ClassJobCategory.RowId == 0 &&
          !isHostile(a, 31, false) && !offensiveSelf(id), $"Wildfire effect only {id}");
}
StatusRow(3148, "枪管热度", 1);
StatusRow(3151, "毒菌冲击启动", 1);
StatusRow(3153, "回转飞锯启动", 1);
StatusRow(3154, "回转飞锯", 2);
StatusRow(3155, "象式浮空炮塔启动中", 1);
StatusRow(3156, "以太炮", 1);
StatusRow(1323, "野火", 2);
StatusRow(2019, "毒菌冲击", 2);

// The runtime passes only the adjusted action of slot 43259. An empty or unresolved
// slot must never select a fallback, even at low HP. No live slot is read here.
var slot = actions.GetRow(Constant("RoleSlot"));
Check(slot.RowId == 43259 && slot.IsPvP && slot.IsRoleAction && !slot.CanTargetSelf &&
      !roleSelf(0, 1000, 60000) && !roleAttack(0, 1000, 60000, 1000), "empty role slot");
(uint Id, uint Category, int Range, int Radius, bool Self)[] roles =
[
    (43244, 121, 0, 0, true), (43246, 122, 0, 0, true), (43249, 123, 0, 15, true),
    (43250, 123, 30, 0, true), (43248, 122, 10, 0, false), (43251, 123, 40, 0, false),
    (43254, 89, 25, 5, false), (43291, 89, 25, 0, false), (43257, 125, 25, 10, false),
];
foreach (var (id, category, range, radius, self) in roles)
{
    var row = actions.GetRow(id);
    Check(row.IsPvP && row.IsRoleAction && row.ClassJobCategory.RowId == category &&
          row.Range == range && row.EffectRange == radius && !row.TargetArea && !row.AffectsPosition &&
          (self ? SelfAbility(row) : row.CanTargetHostile && !row.CanTargetSelf), $"role skill {id}");
}
foreach (var a in pvp)
{
    Check(roleSelf(a.RowId, 1000, 60000) == roles.Any(r => r.Self && r.Id == a.RowId) &&
          roleAttack(a.RowId, 1000, 60000, 1000) == roles.Any(r => !r.Self && r.Id == a.RowId),
          $"unexpected role skill {a.RowId}");
    if (a.IsRoleAction || a.TargetArea || a.AffectsPosition || a.RowId == 29494)
        Check(!offensiveSelf(a.RowId), $"unsafe ordinary self action {a.RowId}");
}

var routes = game.Excel.GetSheet<ActionComboRoute>();
var paladinMenu = menus.GetRow(jobs.Single(j => j.RowId == 19).PvPActionSortRow);
var royal = routes.GetRow(50).Action;
Check(basicAttack(19) == 29058 && paladinMenu.Any(e => e.ActionType == 2 && e.Action.RowId == 50) &&
      royal.Select(a => a.RowId).SequenceEqual(new uint[] { 29058, 29059, 29060, 0, 0, 0, 0 }),
      "Paladin Royal Authority route 50");
// Transformed attacks use proc statuses or combo predecessors, even though the
// client does not let the player assign these individual steps to the hotbar.
(uint Id, uint Previous, uint Ready, int Range, int Radius)[] paladinSteps =
[
    (29058, 0, 0, 5, 0), (29059, 29058, 0, 5, 0), (29060, 29059, 0, 5, 0),
    (29061, 0, 2015, 5, 0), (41428, 0, 4281, 5, 0), (41429, 0, 4282, 5, 0),
    (42194, 0, 3028, 25, 5), (29071, 0, 3250, 25, 5),
    (29072, 29071, 0, 25, 5), (29073, 29072, 0, 25, 5),
];
foreach (var (id, previous, ready, range, radius) in paladinSteps)
{
    var a = actions.GetRow(id);
    Check(!a.IsPlayerAction && isHostile(a, 19, true) && a.CooldownGroup == 58 &&
          a.Range == range && a.EffectRange == radius && a.ActionCombo.RowId == previous &&
          (a.ActionProcStatus.RowId == 0 ? 0u : a.ActionProcStatus.Value.Status.RowId) == ready,
          $"Paladin combo or transformed attack {id}");
    if (ready != 0) StatusRow(ready, a.Name.ExtractText() + "预备", 1);
}
foreach (var (id, range, radius, charges) in new[] { (29062u, 25, 0, 2), (41430u, 8, 8, 0), (41431u, 25, 5, 0) })
{
    var a = actions.GetRow(id);
    Check(a.IsPlayerAction && isHostile(a, 19, true) && a.PreservesCombo && a.MaxCharges == charges &&
          a.Range == range && a.EffectRange == radius && a.AdditionalCooldownGroup == (id == 41431 ? 0 : 58),
          $"Paladin ranged attack {id}");
}
var intervene = actions.GetRow(29065);
Check(intervene is { AffectsPosition: true, Range: 20 } && isHostile(intervene, 19, false) &&
      !isHostile(intervene, 19, true), "Paladin manual dash");
Check(actions.GetRow(29066) is { ClassJob.RowId: 19, IsPvP: true, CanTargetParty: true, CanTargetSelf: false,
      CanTargetAlliance: false, CanTargetHostile: false, AffectsPosition: true, Range: 20 }, "Guardian party dash");
Check(SelfAbility(actions.GetRow(29067)) && actions.GetRow(29067) is { IsPlayerAction: true, Recast100ms: 160 } &&
      actions.GetRow(29068) is { IsPlayerAction: false, EffectRange: 6 } && !offensiveSelf(29068),
      "Holy Sheltron shield and delayed effect");
Check(actions.GetRow(29069) is { ClassJob.RowId: 19, IsPvP: true, ActionCategory.RowId: 15, CanTargetSelf: true,
      AffectsPosition: false, RequiresLineOfSight: false, Range: 0, EffectRange: 15 }, "Phalanx self LB");
StatusRow(1300, "保护", 1);
StatusRow(1301, "被保护", 1);
StatusRow(1302, "神圣领域", 1);
StatusRow(3026, "圣盾阵", 1);
StatusRow(3210, "列阵", 1);

var warrior = routes.GetRow(51).Action;
uint[] steps = [29074, 29075, 29076];
Check(basicAttack(21) == steps[0] && warrior.Count >= steps.Length &&
      menus.GetRow(jobs.Single(j => j.RowId == 21).PvPActionSortRow)
          .Any(entry => entry.ActionType == 2 && entry.Action.RowId == 51), "Warrior combo route 51");
for (var i = 0; i < warrior.Count; i++)
{
    // This job's three-step route is padded with empty slots in the client data.
    if (i >= steps.Length)
    {
        Check(warrior[i].RowId == 0, $"unexpected Warrior combo step {i}");
        continue;
    }
    var step = warrior[i].Value;
    Check(step.RowId == steps[i] && step.ActionCombo.RowId == (i == 0 ? 0u : steps[i - 1]) &&
          step.ClassJob.RowId == 21 && step.ActionCategory.RowId == 3 && step.Range == 5 &&
          isHostile(step, 21, true), $"Warrior combo step {i}");
}
foreach (var (id, radius) in new[] { (29079u, 0), (29084u, 5) })
{
    var a = actions.GetRow(id);
    Check(a.ClassJob.RowId == 21 && a.IsPlayerAction && a.Range == 20 && a.EffectRange == radius && a.AffectsPosition &&
          isHostile(a, 21, false) && !isHostile(a, 21, true) && !offensiveSelf(id),
          $"Warrior manual dash {id}");
}
// Primal Scream requires the dedicated LB path, never the ordinary attack classifier.
var primalScream = actions.GetRow(29083);
Check(primalScream is { IsPlayerAction: true, ClassJob.RowId: 21, ActionCategory.RowId: 15, CastType: 3,
      Range: 12, EffectRange: 12, AffectsPosition: false, RequiresLineOfSight: true, NeedToFaceTarget: true } &&
      primalScream.Name.ExtractText() == "原初的怒号" && isHostile(primalScream, 21, false) &&
      !isHostile(primalScream, 21, true) && !offensiveSelf(29083), "Warrior Primal Scream 12y cone");
foreach (var (id, name, range, radius) in new[] {
    (43243u, "暴怒", 0, 10), (43244u, "铁壁", 0, 0), (43245u, "全力挥打", 5, 0) })
{
    var a = actions.GetRow(id);
    Check(a is { IsPvP: true, IsRoleAction: true, ClassJobCategory.RowId: 121, ActionCategory.RowId: 4,
          TargetArea: false, AffectsPosition: false } && a.Name.ExtractText() == name &&
          matchesRole(a.ClassJobCategory.Value, 21) && a.Range == range && a.EffectRange == radius &&
          SelfAbility(a) == (id != 43245) && isHostile(a, 21, true) == (id == 43245) &&
          !isHostile(a, 31, true), $"Warrior equipped role target {id}");
}
var blota = actions.GetRow(29081);
Check(blota is { IsPlayerAction: true, ActionCategory.RowId: 4, Range: 15, EffectRange: 0,
      RequiresLineOfSight: true, NeedToFaceTarget: true, Recast100ms: 160 } &&
      blota.Name.ExtractText() == "献身" && isHostile(blota, 21, true) && !offensiveSelf(29081),
      "Warrior Blota is a 15y hostile ability");
foreach (var (id, radius) in new[] { (29080u, 6), (29082u, 0) })
{
    var a = actions.GetRow(id);
    Check(SelfAbility(a) && a.IsPlayerAction && a.ClassJob.RowId == 21 && a.Range == 0 &&
          a.EffectRange == radius && offensiveSelf(id), $"Warrior Orogeny or Bloodwhetting {id}");
}
// Classify the transformed skill, even when its original button is a dash or limit break.
foreach (var (id, category, radius, ready) in new[] { (29736u, 3u, 6, 1992u), (41433u, 4u, 10, 4286u) })
{
    var a = actions.GetRow(id);
    Check(a.IsPvP && !a.IsPlayerAction && a.ClassJob.RowId == 21 && a.ActionCategory.RowId == category &&
          a.CastType == 2 && a.ActionProcStatus.Value.Status.RowId == ready &&
          a.CanTargetSelf && !a.CanTargetHostile && !a.TargetArea && !a.AffectsPosition &&
          a.Range == 0 && a.EffectRange == radius && offensiveSelf(id) && !isHostile(a, 21, true),
          $"Warrior self-centered follow-up {id}");
}
// Fell Cleave requires Inner Release (1303) but has no ActionProcStatus row.
foreach (var (id, radius, ready) in new[] { (29077u, 0, 4284u), (29078u, 0, 0u), (41432u, 5, 4285u) })
{
    var a = actions.GetRow(id);
    Check(!a.IsPlayerAction && a.ClassJob.RowId == 21 && a.ActionCategory.RowId == 3 && a.Range == 5 &&
          a.EffectRange == radius && a.CooldownGroup == 58 && a.PreservesCombo &&
          (a.ActionProcStatus.RowId == 0 ? 0u : a.ActionProcStatus.Value.Status.RowId) == ready &&
          !a.AffectsPosition && isHostile(a, 21, true) && !offensiveSelf(id), $"Warrior follow-up {id}");
}
StatusRow(1303, "原初的解放", 1);
StatusRow(1992, "混沌旋风预备", 1);
StatusRow(4168, "铁壁", 1);
StatusRow(4284, "狂魂预备", 1);
StatusRow(4285, "尽毁预备", 1);
StatusRow(4286, "原初的怒震预备", 1);

var route = routes.GetRow(55).Action;
Check(route.Count == 7 && route[0].RowId == basicAttack(20), "Monk combo route");
foreach (var step in route)
    Check(isHostile(step.Value, 20, true) && step.Value.Range >= 5, $"Monk step {step.RowId}");
foreach (var action in actions.Where(r => offensiveSelf(r.RowId)))
    Check(action.IsPvP && action.CanTargetSelf && !action.TargetArea && !action.AffectsPosition &&
        action.ActionCategory.RowId is 2 or 3 or 4 && basicAttack(action.ClassJob.RowId) != 0,
        $"invalid self action {action.RowId}");
foreach (var job in jobs)
{
    var id = job.RowId;
    var abbr = job.Abbreviation.ExtractText();
    var member = typeof(ClassJobCategory).GetProperty(abbr)
        ?? throw new InvalidOperationException("Unknown job category " + abbr);
    var menu = menus.GetRow(job.PvPActionSortRow).Where(entry => entry.ActionType == 1)
        .Select(entry => entry.Action.RowId).ToHashSet();
    foreach (var skill in common)
        Check(menu.Contains(skill.Id) && (bool)member.GetValue(actions.GetRow(skill.Id).ClassJobCategory.Value)!,
              $"{abbr} missing {skill.Name}");
    foreach (var role in roles)
    {
        var category = actions.GetRow(role.Id).ClassJobCategory.Value;
        Check(matchesRole(category, id) == (bool)member.GetValue(category)!, $"{abbr} role {role.Id}");
    }
    var defensive = defense(id, 30000, 60000, 0, [], 0);
    Check(defensive == defenses.GetValueOrDefault(id), $"{abbr} defensive selection");
    if (defensive != 0)
    {
        var a = actions.GetRow(defensive);
        Check(menu.Contains(defensive) && SelfAbility(a) && !a.IsRoleAction && a.ClassJob.RowId == id &&
              a.Range == (a.CanTargetParty ? 30 : 0) && a.EffectRange == (id == 38 ? 5 : 0),
              $"{abbr} defensive target {defensive}");
    }
    var basic = actions.GetRow(basicAttack(id));
    var range = id switch { 19 or 20 or 21 or 22 or 30 or 32 or 34 or 37 or 39 or 41 => 5, 38 => 15, _ => 25 };
    Check(menu.Contains(basic.RowId) && basic.ClassJob.RowId == id && basic.IsPvP &&
          basic.ActionCategory.RowId is 2 or 3 && basic.Range == range && isHostile(basic, id, true),
          $"{abbr} basic attack {basic.RowId} expected range {range}");

    foreach (var row in pvp)
    {
        var own = row.IsRoleAction
            ? row.ClassJobCategory.RowId != 0 && (bool)member.GetValue(row.ClassJobCategory.Value)!
            : row.ClassJob.RowId == id;
        var friendly = row.CanTargetSelf || row.CanTargetParty || row.CanTargetAlliance ||
                       row.CanTargetAlly || row.CanTargetOwnPet || row.CanTargetPartyPet;
        var direct = own && row.CanTargetHostile && !friendly && !row.TargetArea &&
                     row.Range is > 0 and <= 50 && row.ClassJobCategory.RowId != 0;
        var manual = isHostile(row, id, false);
        var auto = isHostile(row, id, true);
        Check(direct || (!manual && !auto), $"{abbr} invalid target or wrong job {row.RowId}");
        Check(!auto || (manual && !row.AffectsPosition && row.ActionCategory.RowId != 15),
              $"{abbr} automatic movement or limit break {row.RowId}");

        // The menu lists combo steps even when IsPlayerAction is false. Role actions
        // use separate lists. Ninja's second limit break is absent from the menu.
        if (!direct || !(menu.Contains(row.RowId) || row.IsRoleAction || row.RowId == 29516)) continue;
        Check(manual, $"{abbr} rejected manual attack {row.RowId}");
        Check(auto == (!row.AffectsPosition && row.ActionCategory.RowId != 15),
              $"{abbr} automatic attack {row.RowId}");
    }
}
var holySpirit = actions.GetRow(7384);
Check(!isHostile(holySpirit, 19, false) && !isHostile(holySpirit, 19, true), "PvE Holy Spirit");
Check(basicAttack(0) == 0 && basicAttack(36) == 0, "unknown and limited jobs");
CheckFullRotation();
Console.WriteLine($"Passed {checks} PvP data checks for {jobs.Length} jobs and {pvp.Length} PvP actions.");

void CheckAstrologian(Dictionary<uint, HashSet<uint>> replacements, Func<uint, uint> parent,
    Func<uint, bool> placeholder)
{
    Check(basicAttack(33) == 29242 && placeholder(29245), "AST opener and Double Cast button");
    // Recast is in tenths of a second. Base spells use group 58 directly or
    // as a second group. All three instant copies spend the same two charges.
    (uint Id, uint Button, uint Category, int Range, int Radius, int Recast, int Group, int Extra, int Charges)[] skills =
    [
        (29242, 29242,  2, 25,  0,  25, 58,  0, 0),
        (29243, 29243,  2, 30,  0, 120,  8, 58, 2),
        (29244, 29244,  2, 25,  8, 160,  1, 58, 0),
        (29245, 29245,  4,  0,  0, 120,  2, 71, 2),
        (29246, 29245,  4, 25,  0, 120,  2, 71, 2),
        (29247, 29245,  4, 30,  0, 120,  2, 71, 2),
        (29248, 29245,  4, 25,  8, 120,  2, 71, 2),
        (29253, 29253,  2,  0, 20, 300,  5, 58, 0),
        (29254, 29253,  4,  0, 20,  10,  6,  0, 0),
        (29255, 29255, 15,  0, 15, 100,  7,  0, 0),
        (41508, 29255,  4, 25,  5,  10, 10,  0, 0),
        (41503, 41503,  4,  0,  0, 200,  3,  0, 0),
        (41504, 41503,  4,  0, 20,  10,  4,  0, 0),
        (41505, 41503,  4,  0, 20,  10,  4,  0, 0),
        (41506, 41506,  4,  0,  0, 240, 11,  0, 0),
        (41507, 41506,  4, 30,  0,  10,  9,  0, 0),
        (43255, 43259,  2, 30,  0,  25, 58,  0, 0),
        (43256, 43259,  2,  0, 15, 300, 26, 58, 0),
        (43257, 43259,  4, 25, 10, 450, 26,  0, 0),
    ];
    foreach (var (id, button, category, range, radius, recast, group, extra, charges) in skills)
    {
        var row = actions.GetRow(id);
        var role = button == slot.RowId;
        Check(row.IsPvP && row.IsRoleAction == role && row.ActionCategory.RowId == category &&
              (role ? matchesRole(row.ClassJobCategory.Value, 33) : row.ClassJob.RowId == 33) &&
              row.IsPlayerAction == (button == id), $"AST job and action category {id}");
        Check(parent(id) == button && placeholder(id) == (id == 29245) &&
              (role || button == id || replacements.TryGetValue(button, out var children) && children.Contains(id)),
            $"AST adjusted button {button} -> {id}");
        Check(row.Cast100ms == (id == 29242 ? 15 : 0) && row.Recast100ms == recast &&
              row.CooldownGroup == group && row.AdditionalCooldownGroup == extra && row.MaxCharges == charges,
            $"AST cast, recast and charges {id}");
        var hostile = id is 29242 or 29244 or 29246 or 29248 or 41508 or 43257;
        var ally = id is 29243 or 29247 or 43255;
        Check(row.CanTargetHostile == hostile && row.CanTargetSelf == (!hostile && id is not (29245 or 41507)) &&
              row.CanTargetParty == ally && row.CanTargetAlly == ally && row.CanTargetAlliance == ally &&
              row.TargetArea == (id == 41507) && row.AffectsPosition == (id is 41506 or 41507) &&
              row.Range == range && row.EffectRange == radius && row.RequiresLineOfSight == (id is not (29254 or 43256)),
            $"AST target flags and range {id}");
    }
    Check(actions.GetRow(29255) is { PrimaryCostType: 14, PrimaryCostValue: 1 } &&
          actions.GetRow(43255) is { PrimaryCostType: 51, PrimaryCostValue: 2000 }, "AST gauge and MP costs");
    foreach (var (id, ready, name) in new[] { (41504u, 4328u, "王冠之贵妇"), (41505u, 4329u, "王冠之领主"),
        (41507u, 4331u, "逆行预备"), (41508u, 4332u, "神谕预备") })
    {
        StatusRow(ready, name, 1);
        var row = actions.GetRow(id);
        Check(row.PrimaryCostType == 10 && row.PrimaryCostValue == ready && row.ActionProcStatus.Value.Status.RowId == ready,
            $"AST required status {id} -> {ready}");
    }
    StatusRow(3099, "吉星相位（日）", 1);
    StatusRow(3100, "吉星相位（夜）", 1);
    StatusRow(3104, "大宇宙", 1);
    StatusRow(3105, "星河漫天", 1);
    StatusRow(3106, "满天星光", 2);
    StatusRow(4330, "本轮", 1);
    StatusRow(4481, "坚石肤", 1);
}

void CheckRotationRanges()
{
    // The two instance helpers depend only on the current pass and whether a
    // separately routed manual button is being evaluated. No game services.
    const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
    var type = kit.GetType("LocalToolkit.PvpCombatModule", true)!;
    var module = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
    var offset = type.GetField("rotationOffset", fields)!;
    var manual = type.GetField("routing", fields)!;
    var range = type.GetMethod("RotationRange", fields)!.CreateDelegate<Func<int, int>>(module);
    var probe = type.GetMethod("ProbeRange", fields)!.CreateDelegate<Func<int, int>>(module);
    foreach (var shift in new[] { 4, -2, -12, 0, 7 })
    {
        offset.SetValue(module, shift);
        foreach (var row in pvp)
        {
            int actual = row.Range;
            int expected = actual > 0 ? Math.Max(1, actual + shift) : actual;
            Check(range(actual) == expected, $"PvP search {row.RowId} with {shift} m");
            if (actual > 0)
                Check(probe(actual) == (shift == 0 ? actual + 1 : expected),
                    $"PvP candidate boundary {row.RowId} with {shift} m");
        }
        manual.SetValue(module, true);
        Check(range(25) == 25 && probe(25) == 26, "manual routing retains original range and probe tolerance");
        manual.SetValue(module, false);
        Check(range(25) == 25 + shift, "automatic range restored after manual routing");
    }
}

// Static reachability only. A button in the menu is not proof of a successful
// cast, and a non-assignable action can still be an important live replacement.
void CheckFullRotation()
{
    T Bind<T>(string type, string method) where T : Delegate =>
        kit.GetType("LocalToolkit." + type, true)!.GetMethod(method, Static)!.CreateDelegate<T>();
    var buttons = Bind<JobActions>("PvpFullRotation", "Buttons");
    var chain = Bind<JobActions>("PvpFullRotation", "Chain");
    var support = Bind<JobActions>("PvpHealerSupport", "Actions");
    var limits = Bind<JobActions>("PvpAllLimits", "Actions");
    var isLimit = Bind<Func<uint, bool>>("PvpAllLimits", "IsLimit");
    var parent = Bind<Func<uint, uint>>("PvpFullRotation", "Parent");
    var placeholder = Bind<Func<uint, bool>>("PvpFullRotation", "Placeholder");
    var nextStep = Bind<Func<uint, uint, float, uint>>("PvpFullRotation", "Step");
    var rows = pvp.ToDictionary(a => a.RowId);
    var errors = new List<string>();
    string Describe(uint id) => rows.TryGetValue(id, out var row) ? $"{id} {row.Name.ExtractText()}" : $"{id} (not PvP)";
    string ListIds(IEnumerable<uint> ids) => string.Join(", ", ids.Order().Select(Describe));

    // ReplaceAction is a subrow sheet. Merge all rows for a button without
    // treating the replacement as an alternative way to reach its parent.
    var replacements = new Dictionary<uint, HashSet<uint>>();
    foreach (var group in game.Excel.GetSubrowSheet<ReplaceAction>())
    foreach (var entry in group)
    {
        var id = entry.Action.RowId;
        if (!rows.ContainsKey(id)) continue;
        if (!replacements.TryGetValue(id, out var children)) replacements[id] = children = [];
        foreach (var child in entry.ReplaceActions)
            if (child.RowId != 0) children.Add(child.RowId);
    }
    CheckAstrologian(replacements, parent, placeholder);
    // CN ActionTransient describes these changes outside ReplaceAction. NIN
    // and VPR transform the combo button. For DNC the menu and the adjusted
    // button use different IDs for the same finisher (29423 and 29470).
    var native = new Dictionary<uint, uint[]>
    {
        [29649] = [30896, 29650, 41473, 29651], [29653] = [30897, 29654, 41474, 29655],
        [29500] = [41452, 29503, 29510, 29707],
        [29106] = [29107, 41442, 29108, 29109, 29110],
        [29470] = [29423],
        [39157] = [39169, 39170, 39171, 39172],
        [39183] = [39174, 39175, 39176, 39177, 39178, 39179, 39180, 39181, 39182],
        [39191] = [39192, 39193, 39194, 39195, 39196],
        [39204] = [39200, 39201, 39202, 39203], [39209] = [39205, 39206, 39207, 39208],
    };
    foreach (var (id, children) in native)
    {
        if (!replacements.TryGetValue(id, out var group)) replacements[id] = group = [];
        foreach (var child in children)
        {
            Check(!rows[child].IsPlayerAction && rows[id].ClassJob.RowId == rows[child].ClassJob.RowId,
                $"CN native replacement {id} -> {child}");
            group.Add(child);
        }
    }
    Check(rows[29423].Name.ExtractText() == rows[29470].Name.ExtractText(), "DNC finisher menu alias");

    // These seven entries appear in the menu but cannot be cast by the player.
    HashSet<uint> effects = [29675, 29676, 29680, 29681, 29240, 29413, 29559];
    foreach (var id in effects)
        Check(!rows[id].IsPlayerAction && (id == 29559
            ? rows[id] is { ClassJob.RowId: 30, CooldownGroup: 0, Recast100ms: 0 }
            : rows[id] is { ClassJob.RowId: uint.MaxValue, CooldownGroup: 77 or 78 }),
            $"CN pet, turret or automatic Doton effect {Describe(id)}");
    uint PolicyId(string policy, string field) =>
        (uint)kit.GetType("LocalToolkit.Pvp" + policy + "Policy", true)!.GetField(field, Static)!.GetRawConstantValue()!;
    HashSet<uint> dedicated =
    [
        PolicyId("Paladin", "Phalanx"), PolicyId("Warrior", "Scream"), PolicyId("Summoner", "Bahamut"),
        PolicyId("Summoner", "Phoenix"), PolicyId("Machinist", "Spite"),
    ];
    HashSet<uint> replaceOnly = [29106, 39183, 41475, 39204, 39209, 29245];
    var shared = common.Select(c => c.Id).ToHashSet();
    var allMenu = new HashSet<uint>();
    var covered = new HashSet<uint>();
    var routeCount = 0;
    Check(jobs.Select(j => j.RowId).ToHashSet().SetEquals(new uint[]
        { 19, 20, 21, 22, 23, 24, 25, 27, 28, 30, 31, 32, 33, 34, 35, 37, 38, 39, 40, 41, 42 }),
        "CN PvP job IDs, excluding base classes and limited jobs");
    foreach (var job in jobs)
    {
        var id = job.RowId;
        var code = job.Abbreviation.ExtractText();
        var sorted = menus.GetRow(job.PvPActionSortRow);
        var menu = sorted.Where(e => e.ActionType == 1).Select(e => e.Action.RowId).ToHashSet();
        allMenu.UnionWith(menu);
        menu.ExceptWith(shared);
        menu.ExceptWith(effects);
        var expected = sorted.Where(e => e.ActionType == 2 && e.Action.RowId != 0)
            .SelectMany(e => routes.GetRow(e.Action.RowId).Action.Select(a => a.RowId).Where(n => n != 0)).ToArray();
        var actual = chain(id).ToArray();
        if (!expected.SequenceEqual(actual))
            errors.Add($"{code} chain expected [{string.Join(",", expected)}], got [{string.Join(",", actual)}]");
        if (expected.Length != 0)
        {
            routeCount++;
            if (basicAttack(id) != expected[0] || nextStep(id, expected[0], 0) != expected[0])
                errors.Add($"{code} wrong opener after combo expiry");
            for (var i = 0; i < expected.Length; ++i)
                if (nextStep(id, expected[i], 1f) != expected[(i + 1) % expected.Length])
                    errors.Add($"{code} wrong combo successor after {expected[i]}");
        }

        var roots = buttons(id).ToArray().Concat(actual).Concat(support(id).ToArray()).Concat(limits(id).ToArray()).ToHashSet();
        roots.UnionWith(dedicated.Where(n => rows[n].ClassJob.RowId == id && isLimit(n)));
        var seen = new HashSet<uint>();
        var jobCoverage = new HashSet<uint>();
        var pending = new Queue<uint>(roots);
        while (pending.TryDequeue(out var n))
        {
            if (!seen.Add(n)) continue;
            if (!rows.TryGetValue(n, out var row) || effects.Contains(n) ||
                (row.IsRoleAction ? !matchesRole(row.ClassJobCategory.Value, id) || parent(n) != slot.RowId :
                    row.ClassJob.RowId != id && !shared.Contains(n)))
            {
                errors.Add($"{code} invalid or wrong-job action {Describe(n)}");
                continue;
            }
            if (isLimit(n) != (row.PrimaryCostType == 14))
                errors.Add($"{code} limit cost mismatch {Describe(n)}");
            var source = parent(n);
            if (roots.Contains(n) && !row.IsRoleAction && source != n &&
                (!replacements.TryGetValue(source, out var known) || !known.Contains(n)))
                errors.Add($"{code} invalid adjusted parent {source} for {Describe(n)}");
            if (replacements.TryGetValue(n, out var children))
                foreach (var child in children) pending.Enqueue(child);
            if (placeholder(n) && !replaceOnly.Contains(n)) continue;
            if (replaceOnly.Contains(n) && (!placeholder(n) || children is not { Count: > 0 }))
                errors.Add($"{code} invalid transform-only button {Describe(n)}");
            if (!row.IsRoleAction && !shared.Contains(n)) jobCoverage.Add(n);
        }
        covered.UnionWith(jobCoverage);
        var friendlyRoles = rows.Values.Where(a => a.IsRoleAction && a.CanTargetParty &&
            matchesRole(a.ClassJobCategory.Value, id)).Select(a => a.RowId);
        foreach (var action in jobCoverage.Concat(friendlyRoles))
        {
            var candidate = rows[action];
            if (!candidate.CanTargetParty || candidate.TargetArea || effects.Contains(action)) continue;
            if (action == 41498 && limits(id).Contains(action) && candidate.CanTargetHostile) continue;
            Check(support(id).Contains(action), $"{code} selected ally route {Describe(action)}");
        }
        var missing = menu.Except(jobCoverage).ToArray();
        if (missing.Length > 0) errors.Add($"{code} missing {ListIds(missing)}");
    }

    // Inventory every non-menu row. Do not inflate menu coverage with hidden
    // replacements, field machinery, shadow attacks, legacy data or hit effects.
    HashSet<uint> hidden = [41465, 41466, 41964, 29516, 29738, 29246, 29247, 29248, 29470, 29267, 39214];
    HashSet<uint> excluded =
    [
        9971, 9973, 9974, 9975, 9977, 9978, 9979, 9980, 9981, 9982, 10057, // field and vehicle
        18923, 18924, 18925, 29517, 29518, 29519, 29520, 29521, 29522, 29708, 41453, 29241, // shadow/pet
        29063, 29089, 29090, 29124, 29403, 29088, 41479, // unused or legacy
        29068, 29498, 41477, 29410, 29411, 29096, 29131, 29557, 29424, 29425, 29426, 29427, 29558,
        29603, 29265, 39187, 39188, 39217, 29534, 29706, 29735, // auxiliary effects and variants
    ];
    var roleIds = pvp.Where(a => a.IsRoleAction).Select(a => a.RowId).ToHashSet();
    foreach (var id in roleIds.Where(n => n != slot.RowId))
        if (parent(id) != slot.RowId || !jobs.Any(j => matchesRole(rows[id].ClassJobCategory.Value, j.RowId)))
            errors.Add($"unmapped role choice {Describe(id)}");
    var outside = rows.Keys.Except(allMenu).Except(roleIds).ToHashSet();
    if (!outside.SetEquals(hidden.Concat(excluded)))
        errors.Add($"non-menu inventory changed, unclassified [{ListIds(outside.Except(hidden).Except(excluded))}], " +
            $"stale [{ListIds(hidden.Concat(excluded).Except(outside))}]");
    if (covered.Overlaps(excluded)) errors.Add("unusable actions declared: " + ListIds(covered.Intersect(excluded)));
    if (!hidden.IsSubsetOf(covered)) errors.Add("unreachable transformed actions: " + ListIds(hidden.Except(covered)));
    if (!effects.IsSubsetOf(allMenu)) errors.Add("stale menu effect exclusions: " + ListIds(effects.Except(allMenu)));
    var expectedMenu = allMenu.Except(effects).Except(shared).ToHashSet();
    Console.WriteLine($"Static PvP coverage: {expectedMenu.Count(covered.Contains)}/{expectedMenu.Count} job entries " +
        $"({replaceOnly.Count} transform-only buttons), {routeCount} routes, {shared.Count} shared actions. " +
        $"Excluded menu effects: {ListIds(effects)}.");
    Console.WriteLine($"Outside menu: {roleIds.Count - 1} role choices via {slot.RowId}, " +
        $"replacements [{ListIds(hidden.Intersect(covered))}], skipped [{ListIds(hidden.Except(covered))}], " +
        $"{excluded.Count} vehicle, pet, legacy or auxiliary rows.");
    Check(errors.Count == 0, "PvP button coverage" + Environment.NewLine + string.Join(Environment.NewLine, errors));
}

delegate ReadOnlySpan<uint> JobActions(uint job);
delegate bool PurifyCheck(uint mp, ReadOnlySpan<uint> statuses);
delegate bool GuardedEnemyCheck(bool enabled, uint action, uint current, uint max, int shield,
    ReadOnlySpan<uint> statuses, ReadOnlySpan<uint> self, uint zone, bool ownMark);
delegate bool GuardCheck(uint hp, uint max, int threshold, ReadOnlySpan<uint> statuses);
delegate uint DefenseChoice(uint job, uint hp, uint max, int shield, ReadOnlySpan<uint> statuses, float seconds);
delegate bool ToolCheck(uint action, ReadOnlySpan<uint> statuses);

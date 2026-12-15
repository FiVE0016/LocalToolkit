using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal sealed record HelpTopic(
    string Title,
    string Purpose,
    string[] Steps,
    string? Scope = null,
    string[]? Commands = null);

internal static class ToolboxHelp
{
    internal static readonly HelpTopic TargetPriority = new(
        "手动目标优先",
        "把手动选中的敌人或队友交给已接入的自动循环。没有锁定时，循环仍可自行选择技能对象。",
        [
            "打开「战斗 → 手动目标优先」并启用，保留你在循环插件中已经开启的自动循环。状态显示「空目标自动循环」时，已适配的循环可以向技能传入对象，游戏仍保持空主目标。",
            "用鼠标、游戏选敌按键或手柄软选后确认，状态会显示所锁定的对象。手动改选会立即转移锁定。需要时可以点「锁定当前目标」或输入 /targetpriority lock。",
            "锁敌时，可用的单体攻击集中在该敌人。锁队友时，可用的单体治疗集中在该队友。技能与锁定对象不匹配、超出施放距离或对象不可用时，该次自动技能会跳过。",
            "已适配的副本脚本可能指定另一个对象。工具箱先尝试直接把对象传给该次技能。如果游戏需要实际选中，工具箱才尝试临时选中，并在该次施放请求返回后恢复你的锁定或空主目标。",
            "Lifestream 传送和 QST 执行任务时可以暂时选中水晶、任务 NPC 或任务目标。活动结束后，同一场景内会恢复之前的手动目标或空选中。换区或换角色时会清除旧目标记录。",
            "锁定的敌人持续脱战或主目标持续丢失时，自动解除锁定并恢复空目标循环。短暂丢失和其他插件借用目标期间会继续保留记录。",
            "按游戏的取消目标键、点「解除锁定」或输入 /targetpriority release 解除锁定。游戏自己的受击选敌开关可以单独设置。",
        ],
        Scope: "适用于已接入的 WrathCombo 和 BossMod PvE 循环。职业、技能、治疗阈值和开打条件由原插件决定。自身技能和范围效果按游戏规则处理。AutoDuty 的部分开怪和交互步骤需要持续选中对象，请留意路线进度。",
        Commands: ["/targetpriority on", "/targetpriority off", "/targetpriority lock", "/targetpriority release", "/targetpriority status"]);

    internal static readonly HelpTopic ManualLock = new(
        "锁定当前目标与解除锁定",
        "手动指定自动循环优先使用的目标，或交还给循环自行选敌。",
        [
            "在可操作的 PvE 场景开启手动目标优先，选中敌人或队友，再点「锁定当前目标」。查看下方状态确认锁定结果。",
            "点「解除锁定」或使用游戏的取消目标键，恢复空目标循环。解除锁定会保留手动目标优先开关。",
        ],
        Commands: ["/targetpriority lock", "/targetpriority release", "/targetpriority status"]);

    internal static readonly HelpTopic TargetDeathRelease = new(
        "目标死亡后自动解除锁定",
        "在打倒当前锁定目标后，恢复空目标自动循环，方便继续处理下一个敌人。",
        [
            "在「战斗 → 手动目标优先」里勾选「目标死亡后自动解除锁定」。此项默认关闭，会记住你的选择。",
            "游戏确认当前锁定目标已经死亡后，工具箱会解除锁定并清除该目标。受支持的循环继续自行选取技能对象，主目标保持为空。",
            "短暂不可选或出范围会保留锁定。主目标持续丢失或锁定的敌人持续脱战，也会解除锁定。",
        ]);

    internal static readonly HelpTopic IncomingAutoTarget = new(
        "受击时自动选中攻击者",
        "控制游戏在没有选中目标时，受敌对技能影响后是否自动选中施放者。",
        [
            "在「战斗 → 受击选敌」里勾选或取消此项。这里直接读写角色设置中的「遭受敌对性质技能时自动选中目标」。",
            "键鼠和手柄各自保存这个选项。若两种模式都会使用，可以切换操作模式后分别设置。",
        ],
        Scope: "发动敌对技能时的自动选中是角色设置中的独立选项。");

    internal static readonly HelpTopic MovementCast = new(
        "移动与咏唱协调",
        "角色走动或即将需要躲避时，推迟已识别的自动读条，减少读到一半被打断。",
        [
            "在「战斗 → 移动与咏唱协调」启用。工具箱会记住这个开关。",
            "战斗时会使用角色的实际移动和已适配的 BossMod 移动提示。手动技能和受即刻咏唱等效果影响的瞬发技能照常。",
        ],
        Scope: "内置技能接口在移动与咏唱协调、手动目标优先、收刀暂停至少一项开启时按需加载。若独立版 MovementCastCoordinator 正在运行，工具箱会让出控制。以下命令仅在内置接口已接入时由工具箱提供。",
        Commands: ["/castcoord status", "/castcoord on", "/castcoord off"]);

    internal static readonly HelpTopic SheathedAutomation = new(
        "收刀时暂停自动操作",
        "用角色的拔刀状态控制已适配插件的自动移动、自动选敌和自动施放。",
        [
            "进入「战斗 → 收刀暂停」，勾选「收刀时暂停自动操作」。角色收刀时自动操作暂停，拔刀后按各插件的原设置继续。手动移动、选敌、拔刀和放技能照常。",
            "开启手动目标优先后，手动锁定有效敌人可暂时解除收刀暂停。何时开始攻击由原循环的设置决定。",
            "AutoDuty 跑副本、等待进本、循环刷本，以及通过「移动／寻路」去兵营、旅馆、地图旗标等地点时，会跳过收刀暂停。",
            "QST（Questionable）执行任务，以及 vnavmesh 自动算路或沿路径移动时，也会跳过收刀暂停。所有这些活动结束后，工具箱会按照当前拔刀状态重新判断。仅加载插件或打开窗口时仍会正常检查武器。",
            "游戏自动收刀也会触发这项功能。战斗页会显示当前是收刀暂停，还是有任务或路线在运行。",
        ],
        Scope: "适用于已接入的 BossMod 和 WrathCombo PvE 自动操作。活动例外取决于能否读到对应插件的运行状态。已提交给游戏的动作仍会结算。");

    internal static readonly HelpTopic WrathTankTarget = new(
        "坦克仇恨与移动选敌",
        "盾姿开启后，移动或站定时都能优先补仇恨。",
        [
            "在「战斗 → 坦克仇恨与移动选敌」启用开关。盾姿开启时，优先接手仇恨明确在非坦队友身上的敌人，再选能打到的未参战怪。",
            "多坦队伍会核对敌视榜。其他坦克已持有的怪和归属不明的怪按普通输出处理。跑动时会补打自己正在拉、近期被队友集中攻击的怪。",
            "已进入战斗时，远程技能够得着更需要补仇恨的目标，可以替代一次近战公共冷却技能。停稳且无仇恨需要补时，恢复选最近的可攻击敌人。",
            "手动锁定和任务临时目标仍优先。关闭此开关后，WrathCombo 会立即继续使用原有的选敌偏好。",
        ],
        Scope: "适用于 PvE 坦克和已接入的 WrathCombo 自动敌对目标技能。自身中心和地面选点技能沿用原有规则。");

    internal static readonly HelpTopic InvincibleTarget = new(
        "处理无敌目标",
        "让自动循环改打可攻击的目标，或等无敌结束后继续。",
        [
            "自动选敌会跳过明确无敌的目标。手动锁定的敌人无敌，或当前所有候选敌人都明确无敌时，自动循环会暂停。无敌解除后自动恢复。",
            "适用于已适配的 WrathCombo 和 BossMod 自动循环，使用 WrathCombo 已装版本的无敌判定。游戏手动技能仍照常。",
        ]);

    internal static readonly HelpTopic BlockedSight = new(
        "视线受阻时自动接近",
        "自动攻击因视线受阻而中断时，借助 vnavmesh 短距离接近敌人。",
        [
            "需要兼容的 WrathCombo 判断视线，并由 vnavmesh 寻路。允许换目标时优先改打可及目标。仅超出射程不会触发追击。",
            "恢复可攻击、你手动移动、目标变化或路线超时时会停止这次接近。AutoDuty、QST、Lifestream、BossMod AI 或已有的 vnavmesh 路线正在控制移动时，工具箱会让出控制。",
        ]);

    internal static readonly HelpTopic SingleTarget = new(
        "锁定敌人时使用单体循环",
        "让 WrathCombo 在手动锁定敌人期间按单体循环选技能。",
        [
            "先开启「手动目标优先」，再勾选「让 WrathCombo 对锁定目标使用单体循环」。",
            "锁定可攻击的敌人后生效。解除锁定、暂停自动操作或任务借用目标时，该规则暂停。",
        ],
        Scope: "只影响 WrathCombo 的循环选择。单体循环中仍可能包含带范围伤害的技能。");

    internal static readonly HelpTopic TwoEnemies = new(
        "两只敌人时切单体",
        "WrathCombo 自动选敌时，连续 5 秒只有相同的两只有效敌人，才按所选规则改用单体循环。",
        [
            "在「战斗 → 战斗目标」选择距离最近或剩余 HP 最少的敌人。选「关闭」可停用。",
            "手动锁定和任务临时目标优先。候选变化会重新计时。坦克还需确认两只都在攻击自己，且自己持有最高仇恨。",
        ]);

    internal static readonly HelpTopic TankStance = new(
        "进本自动开盾姿",
        "进入 PvE 副本后，尝试开启当前坦克职业的盾姿。",
        [
            "在「战斗 → 盾姿与冲刺」勾选进本自动开盾姿。使用坦克职业进本，待过图和剧情结束后检查盾姿。",
            "确认已开盾姿后，同一角色、区域和盾姿技能下不会持续补开。需要换坦时仍可手动关闭。",
        ]);

    internal static readonly HelpTopic Sprint = new(
        "PvE 自动冲刺",
        "冲刺可用时自动尝试施放，站立不动时也可能用掉冷却。",
        [
            "在「战斗 → 盾姿与冲刺」开启自动冲刺。技能排队、动作锁定或施法期间会等待。",
            "需要为机制保留冲刺时关闭此项。只想在收刀时使用，可单独勾选下方的限制。",
        ]);

    internal static readonly HelpTopic SheathedSprint = new(
        "仅在收刀状态下自动冲刺",
        "限制自动冲刺的施放时机，拔出武器时保留冲刺。",
        [
            "先开启 PvE 自动冲刺，再勾选此项。收刀后只要冲刺可用就可能触发。",
            "此限制与「收刀暂停」独立，也不会限制手动使用冲刺。",
        ]);

    internal static readonly HelpTopic ReserveInvulnerability = new(
        "保留坦克无敌",
        "让已接入的自动循环把四种坦克无敌技能留给玩家手动施放。",
        [
            "在「战斗 → 保留坦克无敌」勾选开关，查看 WrathCombo 和 BossMod 各自的接入状态。",
            "需要无敌时由你手动施放。未接入的插件仍按自己的设置运行。",
        ],
        Scope: "此功能不预测致死伤害，也不会在低血量时自动救命。");

    private static readonly (string Title, HelpTopic[] Topics)[] Sections =
    [
        ("多屏窗口管理",
        [
            WindowHelpTopics.Grouping,
            WindowHelpTopics.CandidateControls,
            WindowHelpTopics.AddToGroup,
            WindowHelpTopics.GroupName,
            WindowHelpTopics.Favorites,
            WindowHelpTopics.MemberOwner,
            WindowHelpTopics.RemoveMember,
            WindowHelpTopics.GroupControls,
            WindowHelpTopics.FoldGroup,
            WindowHelpTopics.RecoverGroup,
            WindowHelpTopics.ReleaseGroups,
            WindowHelpTopics.ConfirmGroupClose,
            WindowHelpTopics.HideToCorner,
            WindowHelpTopics.ExpandCorner,
            WindowHelpTopics.Ordering,
            WindowHelpTopics.ToggleAll,
        ]),
        ("窗口行为与诊断",
        [
            WindowHelpTopics.ShiftDock,
            WindowHelpTopics.MultiMonitorPerformance,
            WindowHelpTopics.SeparateViewports,
            WindowHelpTopics.ResizeEdges,
            WindowHelpTopics.MonitorSync,
            WindowHelpTopics.ResizeGroup,
            WindowHelpTopics.SnapEdges,
            WindowHelpTopics.SnapRange,
            WindowHelpTopics.ResizeFeedback,
            WindowHelpTopics.LiveStats,
            WindowHelpTopics.FrameStats,
            WindowHelpTopics.MonitorRefresh,
            WindowHelpTopics.ResizeTrace,
        ]),
        ("战斗 · 选敌与循环",
        [
            IncomingAutoTarget, MovementCast, SheathedAutomation,
            TargetPriority, ManualLock, TargetDeathRelease, SingleTarget, TwoEnemies,
        ]),
        ("战斗 · 坦克与战斗目标",
        [
            WrathTankTarget, TankStance, Sprint, SheathedSprint, ReserveInvulnerability, InvincibleTarget, BlockedSight,
        ]),
        ("道具与收纳",
        [
            MaintenanceHelpTopics.Potions, MaintenanceHelpTopics.PotionDutyOnly, MaintenanceHelpTopics.Dresser,
            MaintenanceHelpTopics.Cabinet, MaintenanceHelpTopics.CabinetModified,
        ]),
        ("插件汉化", [MaintenanceHelpTopics.Translations, .. MaintenanceHelpTopics.TranslationOptions.Values]),
        ("维护 · Daily Routines 兼容", [MaintenanceHelpTopics.DailyCompatibility]),
        ("维护 · 启动、退出与闲置", [MaintenanceHelpTopics.Session, MaintenanceHelpTopics.ExitCountdown, MaintenanceHelpTopics.Idle]),
        ("维护 · 插件图标与仓库",
        [
            MaintenanceHelpTopics.IconsAuto, MaintenanceHelpTopics.IconsFill, MaintenanceHelpTopics.IconsReload,
            MaintenanceHelpTopics.RepoAuto, MaintenanceHelpTopics.RepoRetry,
        ]),
        ("维护 · 分队号令栏与身位诊断", [MaintenanceHelpTopics.Squadron, MaintenanceHelpTopics.Positional]),
    ];

    internal static float InlineWidth => ImGui.GetStyle().ItemSpacing.X + ButtonWidth;
    private static float ButtonWidth => ImGui.CalcTextSize("?").X + 2 * ImGui.GetStyle().FramePadding.X;

    internal static void SameLineIfFits(float width)
    {
        // Use the current cell's right edge. A long plugin name can otherwise clip the entire button.
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right)
            ImGui.SameLine();
    }

    internal static void Inline(HelpTopic topic)
    {
        const string popup = "##ToolboxFeatureHelp";
        SameLineIfFits(ButtonWidth);
        ImGui.PushID(topic.Title);
        try
        {
            if (ImGui.SmallButton("?"))
                ImGui.OpenPopup(popup);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"查看「{topic.Title}」的用途和操作步骤");
            if (!ImGui.IsPopupOpen(popup))
                return;

            var scale = ImGui.GetFontSize();
            var width = Math.Clamp(scale * 28, 320f, 560f);
            var maxHeight = Math.Clamp(scale * 25, 260f, 550f);
            ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0f), new Vector2(width, maxHeight));
            if (ImGui.BeginPopup(popup))
            {
                try
                {
                    ImGui.TextUnformatted(topic.Title);
                    ImGui.Separator();
                    DrawTopic(topic);
                }
                finally { ImGui.EndPopup(); }
            }
        }
        finally { ImGui.PopID(); }
    }

    internal static void DrawManual()
    {
        var visible = ImGui.BeginChild("##ToolboxManual", Vector2.Zero, false);
        try
        {
            if (!visible)
                return;

            ImGui.TextUnformatted($"自用工具箱  {typeof(Plugin).Assembly.GetName().Version}");
            ImGui.TextWrapped("用 /windowfix 打开工具箱。按下方分类查找功能，或点设置旁的「?」查看同一份说明。");
            ImGui.TextWrapped("窗口组合、装备收纳和维护可单独使用。汉化与战斗协作需要对应插件已加载，实际接入状态请看各页提示。");
            ImGui.Spacing();
            for (var i = 0; i < Sections.Length; i++)
            {
                var (title, topics) = Sections[i];
                if (!ImGui.CollapsingHeader(title, i == 0 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
                    continue;

                ImGui.PushID(title);
                try
                {
                    foreach (var topic in topics)
                    {
                        if (!ImGui.TreeNode(topic.Title))
                            continue;
                        try { DrawTopic(topic); }
                        finally { ImGui.TreePop(); }
                    }
                }
                finally { ImGui.PopID(); }
            }
        }
        finally { ImGui.EndChild(); }
    }

    private static void DrawTopic(HelpTopic topic)
    {
        ImGui.TextUnformatted("用途");
        ImGui.TextWrapped(topic.Purpose);
        ImGui.Spacing();
        ImGui.TextUnformatted("使用方法");
        for (var i = 0; i < topic.Steps.Length; i++)
            ImGui.TextWrapped($"{i + 1}. {topic.Steps[i]}");

        if (!string.IsNullOrEmpty(topic.Scope))
        {
            ImGui.Spacing();
            ImGui.TextUnformatted("适用范围与注意事项");
            ImGui.TextWrapped(topic.Scope);
        }

        if (topic.Commands is { Length: > 0 } commands)
        {
            ImGui.Spacing();
            ImGui.TextUnformatted("相关命令");
            foreach (var command in commands)
                ImGui.TextWrapped(command);
        }
    }
}

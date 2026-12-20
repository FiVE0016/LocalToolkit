using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private enum PvpPage { Jobs, Targets, Survival, Tactics, Stats }
    private const uint MonkJob = 20;
    private static readonly string[] PvpPages = ["职业", "选敌", "生存", "战术", "统计"];
    private static readonly uint[] PvpJobs =
        [PvpPaladinPolicy.Job, PvpWarriorPolicy.Job, PvpSummonerPolicy.Job, PvpMachinistPolicy.Job, MonkJob];
    private static PvpPage pvpPage;
    private static uint pvpPreviewJob;
    private static uint? pvpLastJob;
    private static string? pvpSaveError, pvpAllSkillsError, pvpStartError;
    private static string? pvpTargetingError, pvpPreferSelectedError, pvpPracticeError;
    private static string? pvpFocusFireError, pvpBurstGuardError;
    private static string? pvpSheathedError, pvpMachinistError, pvpSprintError, pvpElixirError;
    private static string? pvpIconError, pvpSealRockIconError;
    private static string? pvpMountError, pvpMountChoiceError;
    private static string? pvpSummonerLimitError, pvpSummonerCometError;
    private static string? pvpPaladinLimitError, pvpWarriorLimitError, pvpWarriorFrontlinePullError;
    private static long pvpMacroCopiedUntil;
    private static string? pvpPurifyError, pvpGuardError, pvpHealError, pvpAbilitiesError, pvpRoleError;
    private static int? pvpGuardEdit, pvpHealEdit;

    internal static void SelectPvpTopic(HelpTopic topic)
    {
        pvpPage = topic switch
        {
            _ when ToolboxHelp.TacticalTopics.Contains(topic) => PvpPage.Tactics,
            _ when topic == ToolboxHelp.PvpStats => PvpPage.Stats,
            _ when topic == ToolboxHelp.PvpTargeting || topic == ToolboxHelp.PvpPreferSelected ||
                   topic == ToolboxHelp.PvpFocusFire || topic == ToolboxHelp.PvpWhileSheathed ||
                   topic == ToolboxHelp.PvpPractice => PvpPage.Targets,
            _ when topic == ToolboxHelp.PvpAutoPurify || topic == ToolboxHelp.PvpAutoGuard ||
                   topic == ToolboxHelp.PvpGuardThreshold || topic == ToolboxHelp.PvpBurstGuard ||
                   topic == ToolboxHelp.PvpAutoRecuperate || topic == ToolboxHelp.PvpHealThreshold ||
                   topic == ToolboxHelp.PvpSealRockMount || topic == ToolboxHelp.PvpAutoSprint || topic == ToolboxHelp.PvpAutoElixir => PvpPage.Survival,
            _ => PvpPage.Jobs,
        };
        pvpPreviewJob = topic switch
        {
            _ when topic == ToolboxHelp.PvpPaladinLimit => PvpPaladinPolicy.Job,
            _ when topic == ToolboxHelp.PvpWarriorLimit || topic == ToolboxHelp.PvpWarriorFrontlinePull => PvpWarriorPolicy.Job,
            _ when topic == ToolboxHelp.PvpSummonerLimit || topic == ToolboxHelp.PvpSummonerComet => PvpSummonerPolicy.Job,
            _ when topic == ToolboxHelp.PvpMachinistAllAttacks || topic == ToolboxHelp.PvpMachinistStableIcon => PvpMachinistPolicy.Job,
            _ when topic == ToolboxHelp.WrathPvpMonkFix => MonkJob,
            _ => 0,
        };
        // A search may open this page for the first time after a job change.
        pvpLastJob = null;
    }

    internal static void DrawPvp(WrathPvpMonkFix? monk, PvpCombatModule? combat)
    {
        if (combat == null)
        {
            ImGui.TextWrapped("PvP 选敌与自动循环未加载，请查看卫月日志。");
            ToolboxHelp.Inline(ToolboxHelp.PvpRotation);
            ToolboxUi.Section("武僧");
            DrawPvpMonk(monk?.Preferences, monk?.Status, false);
            return;
        }

        var current = combat.CurrentJob;
        if (pvpLastJob is { } previous && previous != current) pvpPreviewJob = 0;
        pvpLastJob = current;
        DrawPvpSwitch(combat, false);
        var mode = combat.Preferences.Current.PvpWhileSheathed ? "收刀也输出" : "收刀暂停";
        DrawPvpText($"{PvpJobName(current)}  ·  {mode}  ·  {combat.ShortStatus}");
        ImGui.Spacing();
        DrawPvpPages();
        ImGui.Spacing();

        switch (pvpPage)
        {
            case PvpPage.Jobs:
                DrawPvpJobs(combat.Preferences, current, monk);
                break;
            case PvpPage.Targets:
                DrawPvpTargets(combat.Preferences);
                break;
            case PvpPage.Survival:
                DrawPvpSurvival(combat);
                break;
            case PvpPage.Tactics:
                DrawPvpTactics(combat);
                break;
            case PvpPage.Stats:
                ImGui.TextUnformatted("统计说明 · /ltpvp stats");
                ToolboxHelp.Inline(ToolboxHelp.PvpStats);
                combat.DrawMatchReport();
                ImGui.TextWrapped("主表只统计工具箱自动提交的技能。防御重叠另列手动及其他来源。同一次停顿可能被检查多次。");
                ToolboxUi.Section("本次加载 · /ltpvp status");
                DrawPvpText(combat.Status);
                break;
        }
    }

    internal static void DrawPvpQuick(PvpCombatModule combat)
    {
        // The quick window always follows the active job, even while previewing another one.
        var current = combat.CurrentJob;
        var preferences = combat.Preferences;
        DrawPvpSwitch(combat, true);
        DrawPvpAllSkills(preferences, true);
        ToolboxUi.Section(PvpJobName(current));
        DrawPvpJobOptions(preferences, current, true);
        ToolboxUi.Section("通用");
        DrawPvpFocus(preferences);
        DrawPvpSheathed(preferences);
        DrawPvpGuard(preferences);
        ImGui.Spacing();
        DrawPvpText(combat.ShortStatus);
    }

    private static void DrawPvpSwitch(PvpCombatModule combat, bool quick)
    {
        var rotation = combat.RotationEnabled;
        if (ToolboxUi.Toggle(quick ? "自动循环" : "自动循环总开关", ref rotation)) combat.ToggleRotation();
        ToolboxHelp.Inline(ToolboxHelp.PvpRotation);

        var macro = quick ? "复制宏" : "复制总开关宏";
        const string window = "战斗小窗";
        var padding = 2 * ImGui.GetStyle().FramePadding.X;
        var macroWidth = ImGui.CalcTextSize(macro).X + padding;
        var windowWidth = ImGui.CalcTextSize(window).X + padding;
        var remaining = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X - ImGui.GetItemRectMax().X;
        var wrapMacro = !quick && remaining < macroWidth + windowWidth + 2 * ImGui.GetStyle().ItemSpacing.X;
        if (!wrapMacro)
        {
            ToolboxHelp.SameLineIfFits(macroWidth);
            DrawPvpMacro(macro);
        }
        if (quick) return;

        ToolboxHelp.SameLineIfFits(windowWidth);
        var offset = ImGui.GetContentRegionAvail().X - windowWidth;
        if (offset > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
        if (ToolboxUi.Tab(window, combat.QuickOpen, windowWidth)) combat.QuickOpen = !combat.QuickOpen;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("显示或隐藏独立小窗。关闭主界面时小窗保持打开。");
        if (wrapMacro) DrawPvpMacro(macro);
    }

    private static void DrawPvpMacro(string label)
    {
        if (ImGui.Button(label))
        {
            ImGui.SetClipboardText(PvpTargetPolicy.ToggleMacro);
            pvpMacroCopiedUntil = Environment.TickCount64 + 2500;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Environment.TickCount64 < pvpMacroCopiedUntil
                ? "已复制 /ltpvp toggle。"
                : "将 /ltpvp toggle 粘贴到游戏宏，拖到热键栏即可切换，不改变登录时的设置。");
    }

    private static void DrawPvpText(string text)
    {
        ImGui.PushTextWrapPos(0f);
        try { ImGui.TextUnformatted(text); }
        finally { ImGui.PopTextWrapPos(); }
    }

    private static void DrawPvpPages()
    {
        var available = ImGui.GetContentRegionAvail().X;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var min = ImGui.CalcTextSize("职业").X + 2 * ImGui.GetStyle().FramePadding.X;
        var columns = available >= PvpPages.Length * (min + spacing) - spacing ? PvpPages.Length :
            available >= 3 * min + 2 * spacing ? 3 : available >= 2 * min + spacing ? 2 : 1;
        var width = MathF.Max(1, MathF.Floor((available - (columns - 1) * spacing) / columns));
        for (var i = 0; i < PvpPages.Length; i++)
        {
            if (i % columns != 0) ImGui.SameLine();
            if (ToolboxUi.Tab(PvpPages[i], pvpPage == (PvpPage)i, width)) pvpPage = (PvpPage)i;
        }
    }

    private static string PvpJobName(uint job) => job switch
    {
        PvpPaladinPolicy.Job => "骑士", MonkJob => "武僧", PvpSummonerPolicy.Job => "召唤师", PvpMachinistPolicy.Job => "机工士",
        PvpWarriorPolicy.Job => "战士", 22 => "龙骑士", 23 => "吟游诗人", 24 => "白魔法师", 25 => "黑魔法师",
        28 => "学者", 30 => "忍者", 32 => "暗黑骑士", 33 => "占星术士", 34 => "武士", 35 => "赤魔法师",
        37 => "绝枪战士", 38 => "舞者", 39 => "钐镰客", 40 => "贤者", 41 => "蝰蛇剑士", 42 => "绘灵法师",
        _ => "未识别职业",
    };

    private static void DrawPvpAllSkills(ToolboxPreferences preferences, bool quick)
    {
        DrawCombatOption(preferences, null, ToolboxHelp.PvpAllSkills,
            "全职业自动技能", static c => c.PvpAllSkills,
            static (c, value) => c.PvpAllSkills = value, ref pvpAllSkillsError);
        if (preferences.Current.PvpAllSkills)
            ImGui.TextWrapped(quick ? "可自动位移、支援和使用极限技。" :
                "正式对局中可自动位移、卫护队友和使用极限技。连按普通输出键时，自动循环优先。");
        else if (!quick)
            ImGui.TextWrapped("当前使用原有职业专用模式。请在 WrathCombo 开启当前职业的 PvP 连击和自定义单体输出键。");
    }

    private static void DrawPvpJobs(ToolboxPreferences preferences, uint current, WrathPvpMonkFix? monk)
    {
        DrawPvpAllSkills(preferences, false);
        var follow = $"跟随当前职业 · {PvpJobName(current)}";
        ImGui.SetNextItemWidth(MathF.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 15));
        if (ImGui.BeginCombo("##PvpJob", pvpPreviewJob == 0 ? follow : $"查看 · {PvpJobName(pvpPreviewJob)}"))
        {
            try
            {
                if (ImGui.Selectable(follow, pvpPreviewJob == 0)) pvpPreviewJob = 0;
                foreach (var job in PvpJobs)
                    if (ImGui.Selectable(PvpJobName(job), pvpPreviewJob == job))
                        pvpPreviewJob = job == current ? 0 : job;
            }
            finally { ImGui.EndCombo(); }
        }
        var shown = pvpPreviewJob == 0 ? current : pvpPreviewJob;
        DrawPvpJobOptions(preferences, shown, false, monk);
        ToolboxUi.Section("全职业通用");
        DrawCombatOption(preferences, null, ToolboxHelp.PvpSealRockStableIcon,
            "稳定尘封秘岩单体键图标", static c => c.PvpSealRockStableIcon,
            static (c, value) => c.PvpSealRockStableIcon = value, ref pvpSealRockIconError);
        DrawPvpAbilities(preferences);
        ImGui.TextWrapped("职能技按纷争前线或烈羽争锋中实际装备的技能施放。工具箱不会更换你的选择。");
        ImGui.Spacing();
        DrawCombatOption(preferences, null, ToolboxHelp.PvpStartEnabled,
            "登录或重载时开启 PvP 自动循环", static c => c.PvpStartEnabled,
            static (c, value) => c.PvpStartEnabled = value, ref pvpStartError);
    }

    private static void DrawPvpJobOptions(ToolboxPreferences preferences, uint job, bool quick, WrathPvpMonkFix? monk = null)
    {
        switch (job)
        {
            case PvpPaladinPolicy.Job:
                DrawCombatOption(preferences, null, ToolboxHelp.PvpPaladinLimit,
                    "自动列阵（极限技）", static c => c.PvpPaladinLimit,
                    static (c, value) => c.PvpPaladinLimit = value, ref pvpPaladinLimitError);
                if (!quick && preferences.Current.PvpPaladinLimit)
                    DrawPvpText("正式对局中，进入战斗且极限槽满后，自身血量不超过 40% 或 15 米内至少两名存活队友血量不超过 50% 时尝试列阵。已有列阵或神圣领域的队友不计入。");
                break;
            case PvpWarriorPolicy.Job:
                DrawCombatOption(preferences, null, ToolboxHelp.PvpWarriorLimit,
                    quick ? "自动使用原初的怒号" : "自动使用原初的怒号（极限技）", static c => c.PvpWarriorLimit,
                    static (c, value) => c.PvpWarriorLimit = value, ref pvpWarriorLimitError);
                DrawCombatOption(preferences, null, ToolboxHelp.PvpWarriorFrontlinePull,
                    "纷争前线主动献身", static c => c.PvpWarriorFrontlinePull,
                    static (c, value) => c.PvpWarriorFrontlinePull = value, ref pvpWarriorFrontlinePullError);
                if (preferences.Current.PvpWarriorLimit)
                    ImGui.TextWrapped("原初的解放持续 15 秒，期间无法使用防御。");
                if (preferences.Current.PvpWarriorFrontlinePull)
                    ImGui.TextWrapped(quick ? "献身可能主动开战。" :
                        "近战无目标时，可直接拉取 5 米外、15 米内的敌人，可能主动开战。");
                if (!quick)
                {
                    ImGui.TextWrapped(preferences.Current.PvpAllSkills
                        ? "可自动使用猛攻和蛮荒崩裂，突进后可能深入敌群。"
                        : "猛攻和蛮荒崩裂保留手动。献身需在 WrathCombo 中开启。");
                    if (preferences.Current.PvpAutoRole)
                        ImGui.TextWrapped("战场职能技可用铁壁、暴怒或全力挥打。全力挥打会击退敌人，优先对防御目标使用。");
                }
                break;
            case PvpSummonerPolicy.Job:
                DrawCombatOption(preferences, null, ToolboxHelp.PvpSummonerLimit,
                    "自动使用极限技", static c => c.PvpSummonerLimit,
                    static (c, value) => c.PvpSummonerLimit = value, ref pvpSummonerLimitError);
                if (!quick && preferences.Current.PvpSummonerLimit)
                    ImGui.TextWrapped("满槽后优先用不死鸟救援多名低血量队员，敌人聚集时可召唤龙神。");
                DrawCombatOption(preferences, null, ToolboxHelp.PvpSummonerComet,
                    "自动施放彗星", static c => c.PvpSummonerComet,
                    static (c, value) => c.PvpSummonerComet = value, ref pvpSummonerCometError);
                if (preferences.Current.PvpSummonerComet)
                    ImGui.TextWrapped(!preferences.Current.PvpAutoRole
                        ? "战场职能技已关闭，彗星不会自动施放。"
                        : quick ? "彗星咏唱 2.5 秒，无法移动或中断。"
                        : "装备彗星、站定且周围安全时，才对聚集的敌人施放。咏唱 2.5 秒，无法移动或中断。");
                break;
            case PvpMachinistPolicy.Job:
                DrawCombatOption(preferences, null, ToolboxHelp.PvpMachinistAllAttacks,
                    "自动使用全部攻击技能", static c => c.PvpMachinistAllAttacks,
                    static (c, value) => c.PvpMachinistAllAttacks = value, ref pvpMachinistError);
                DrawCombatOption(preferences, null, ToolboxHelp.PvpMachinistStableIcon,
                    "稳定单体键图标", static c => c.PvpMachinistStableIcon,
                    static (c, value) => c.PvpMachinistStableIcon = value, ref pvpIconError);
                if (preferences.Current.PvpMachinistAllAttacks)
                    ImGui.TextWrapped(quick ? "可消耗极限槽或击退敌人。" :
                        "魔弹射手会消耗极限槽，霰弹枪可击退敌人。炮塔优先覆盖交战区域和战术水晶。");
                break;
            case MonkJob:
                DrawPvpMonk(quick ? preferences : monk?.Preferences, monk?.Status, quick);
                break;
            default:
                if (quick) DrawPvpAbilities(preferences);
                else ImGui.TextWrapped("当前职业使用通用设置。可在上方查看其他职业的专属选项。");
                break;
        }
    }

    private static void DrawPvpMonk(ToolboxPreferences? preferences, string? status, bool quick)
    {
        DrawCombatOption(preferences, status, ToolboxHelp.WrathPvpMonkFix,
            "修复单体连击键空白", static c => c.WrathPvpMonkFix,
            static (c, value) => c.WrathPvpMonkFix = value, ref pvpSaveError);
        if (!quick)
            ImGui.TextWrapped("只修复红莲神髓期间的自定义单体键判断，不会施放技能。仅适配 WrathCombo 1.0.4.29，更新后补丁会自动停用。");
    }

    private static void DrawPvpAbilities(ToolboxPreferences preferences)
    {
        DrawCombatOption(preferences, null, ToolboxHelp.PvpAutoAbilities,
            "补充职业能力技", static c => c.PvpAutoAbilities, static (c, value) => c.PvpAutoAbilities = value,
            ref pvpAbilitiesError);
        DrawCombatOption(preferences, null, ToolboxHelp.PvpAutoRole,
            "使用部分大规模战场职能技", static c => c.PvpAutoRole, static (c, value) => c.PvpAutoRole = value,
            ref pvpRoleError);
    }

    private static void DrawPvpTargets(ToolboxPreferences preferences)
    {
        ToolboxUi.Section("攻击与支援目标");
        DrawCombatOption(preferences, null, ToolboxHelp.PvpTargeting,
            "按键时选有效血量最低的敌人", static c => c.PvpTargeting,
            static (c, value) => c.PvpTargeting = value, ref pvpTargetingError);
        DrawCombatOption(preferences, null, ToolboxHelp.PvpPreferSelected,
            "手动目标优先（敌人和队友）", static c => c.PvpPreferSelected,
            static (c, value) => c.PvpPreferSelected = value, ref pvpPreferSelectedError);
        DrawPvpFocus(preferences);
        ImGui.TextWrapped("选中敌人时优先攻击它，优先级高于集火。选中队友时优先给他增益、护盾和治疗，攻击照常选敌。技能无法对当前目标使用时按原规则选择，不切换目标栏。");
        ToolboxUi.Section("自动循环范围");
        DrawPvpSheathed(preferences);
        DrawCombatOption(preferences, null, ToolboxHelp.PvpPractice,
            "允许自动循环攻击狼狱木人", static c => c.PvpPractice,
            static (c, value) => c.PvpPractice = value, ref pvpPracticeError);
    }

    private static void DrawPvpFocus(ToolboxPreferences preferences) =>
        DrawCombatOption(preferences, null, ToolboxHelp.PvpFocusFire,
            "跟随队友集火", static c => c.PvpFocusFire,
            static (c, value) => c.PvpFocusFire = value, ref pvpFocusFireError);

    private static void DrawPvpSheathed(ToolboxPreferences preferences)
    {
        DrawCombatOption(preferences, null, ToolboxHelp.PvpWhileSheathed,
            "收刀时也自动循环", static c => c.PvpWhileSheathed,
            static (c, value) => c.PvpWhileSheathed = value, ref pvpSheathedError);
        if (preferences.Current.PvpWhileSheathed)
            ImGui.TextWrapped("收刀靠近敌人也可能开战。关闭总开关或用 /ltpvp off 停止。");
    }

    private static void DrawPvpGuard(ToolboxPreferences preferences) =>
        DrawCombatOption(preferences, null, ToolboxHelp.PvpAutoGuard,
            "自动防御", static c => c.PvpAutoGuard, static (c, value) => c.PvpAutoGuard = value,
            ref pvpGuardError);

    private static void DrawPvpSurvival(PvpCombatModule combat)
    {
        var preferences = combat.Preferences;
        ToolboxUi.Section("战斗中");
        DrawCombatOption(preferences, null, ToolboxHelp.PvpAutoPurify,
            "自动净化", static c => c.PvpAutoPurify, static (c, value) => c.PvpAutoPurify = value,
            ref pvpPurifyError);
        DrawPvpGuard(preferences);
        if (preferences.Current.PvpAutoGuard)
        {
            DrawPvpThreshold(preferences, ToolboxHelp.PvpGuardThreshold, preferences.Current.PvpGuardThreshold,
                5, 50, static (c, value) => c.PvpGuardThreshold = value, ref pvpGuardEdit, ref pvpGuardError);
            ImGui.Indent();
            DrawCombatOption(preferences, null, ToolboxHelp.PvpBurstGuard,
                "血量骤降时提前防御", static c => c.PvpBurstGuard,
                static (c, value) => c.PvpBurstGuard = value, ref pvpBurstGuardError);
            ImGui.Unindent();
        }
        else
        {
            // Reveal the prerequisite when a search hit points to a hidden child setting.
            ToolboxUi.Reveal(ToolboxHelp.PvpGuardThreshold);
            ToolboxUi.Reveal(ToolboxHelp.PvpBurstGuard);
            ImGui.TextWrapped("开启后可设置防御触发血量和提前防御。");
        }
        DrawCombatOption(preferences, null, ToolboxHelp.PvpAutoRecuperate,
            "自动自愈", static c => c.PvpAutoRecuperate, static (c, value) => c.PvpAutoRecuperate = value,
            ref pvpHealError);
        if (preferences.Current.PvpAutoRecuperate)
            DrawPvpThreshold(preferences, ToolboxHelp.PvpHealThreshold, preferences.Current.PvpHealThreshold,
                10, 90, static (c, value) => c.PvpHealThreshold = value, ref pvpHealEdit, ref pvpHealError);
        else
        {
            ToolboxUi.Reveal(ToolboxHelp.PvpHealThreshold);
            ImGui.TextWrapped("开启后可设置自愈触发血量。");
        }
        ImGui.TextWrapped("依次检查净化、防御和自愈。净化和自愈各需 2000 MP。防御期间暂停出招。");
        ToolboxUi.Section("移动与休整");
        DrawCombatOption(preferences, null, ToolboxHelp.PvpSealRockMount,
            "尘封秘岩移动时自动上坐骑", static c => c.PvpSealRockMount,
            static (c, value) => c.PvpSealRockMount = value, ref pvpMountError);
        if (preferences.Current.PvpSealRockMount)
        {
            ImGui.Indent();
            ImGui.TextWrapped($"{PvpMountWindow.EnemyRadius} 米内有存活敌方玩家时不上坐骑。");
            ImGui.TextWrapped($"首选坐骑 · {combat.PreferredMountName}");
            var ridden = combat.RiddenMount;
            ImGui.BeginDisabled(ridden == 0);
            var useCurrent = ImGui.SmallButton("使用当前骑乘的坐骑");
            ImGui.EndDisabled();
            ImGui.SameLine();
            var random = ImGui.SmallButton("改用随机坐骑");
            if (random || useCurrent && ridden != 0)
            {
                try
                {
                    preferences.Update(next => next.PvpSealRockMountId = random ? 0u : ridden);
                    pvpMountChoiceError = null;
                }
                catch (Exception error) { pvpMountChoiceError = $"未能保存首选坐骑。{DiagnosticPrivacy.Error(error)}"; }
            }
            if (pvpMountChoiceError != null) ImGui.TextWrapped(pvpMountChoiceError);
            ImGui.Unindent();
        }
        DrawCombatOption(preferences, null, ToolboxHelp.PvpAutoSprint,
            "移动时自动补充冲刺", static c => c.PvpAutoSprint, static (c, value) => c.PvpAutoSprint = value,
            ref pvpSprintError);
        DrawCombatOption(preferences, null, ToolboxHelp.PvpAutoElixir,
            "自动使用军用圣灵药", static c => c.PvpAutoElixir,
            static (c, value) => c.PvpAutoElixir = value, ref pvpElixirError);
        ImGui.TextWrapped("冲刺和军用圣灵药在脱战后也能使用。缺少 HP 或 MP 时，站定且周围 25 米无敌人满 1 秒后才尝试用药。");
    }

    private static void DrawPvpThreshold(ToolboxPreferences preferences, HelpTopic help, int current,
        int min, int max, Action<Configuration, int> write, ref int? draft, ref string? saveError)
    {
        ImGui.Indent();
        var value = Math.Clamp(draft ?? current, min, max);
        var available = ImGui.GetContentRegionAvail().X;
        var width = available - ImGui.CalcTextSize(help.Title).X - ImGui.GetStyle().ItemInnerSpacing.X - ToolboxHelp.InlineWidth;
        var wrap = width < ImGui.GetFontSize() * 4;
        if (wrap)
        {
            ImGui.TextUnformatted(help.Title);
            ToolboxHelp.Inline(help);
        }
        ImGui.SetNextItemWidth(wrap ? available : MathF.Min(width, ImGui.GetFontSize() * 9));
        ImGui.SliderInt(wrap ? "##" + help.Title : help.Title, ref value, min, max, "%d%%", ImGuiSliderFlags.AlwaysClamp);
        draft = ImGui.IsItemActive() ? value : null;
        if (ImGui.IsItemDeactivatedAfterEdit() && value != current)
        {
            try
            {
                preferences.Update(next => write(next, value));
                saveError = null;
            }
            catch (Exception error)
            {
                saveError = $"{help.Title}保存失败，仍沿用原设置。{DiagnosticPrivacy.Error(error)}";
            }
        }
        if (!wrap) ToolboxHelp.Inline(help);
        ImGui.Unindent();
    }
}

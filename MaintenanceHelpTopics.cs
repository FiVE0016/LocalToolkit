namespace LocalToolkit;

internal static class MaintenanceHelpTopics
{
    internal static readonly HelpTopic DailyCompatibility = new(
        "Daily Routines 兼容与安装更新",
        "当工具箱先用 Harmony 接入其他插件时，Daily 初始化可能报空引用。卫月有时仍会显示「已加载」，但 Daily 的模块列表为空。游戏外给无关方法加补丁也能复现，具体哪个对象为空尚未确认。",
        [
            "平时无需勾选。工具箱会等卫月报告 Daily 加载完成，再接入 BossMod、WrathCombo 界面汉化和战斗联动。窗口管理与独立的资源补译照常工作。",
            "要安装、更新或重新启用 Daily，先在「维护 → Daily Routines 兼容」勾选「安装与更新模式」，完整退出游戏再启动。当前进程一旦用过补丁，只关闭工具箱也可能继续报错。",
            "在新进程完成安装或更新，打开 Daily 确认能看到模块列表，再取消勾选。联动会自动恢复，未取消时会一直暂停。",
            "若列表仍为空，在卫月日志查找「Daily 兼容」和「实例化模块时发生错误」，核对 Daily 与工具箱接入的先后顺序。",
        ],
        Scope: "普通模式下，连续 2 秒未发现 Daily 就正常接入。若已登记但未加载，最多等待 45 秒。启动较慢时可提前开启安装与更新模式。",
        Commands: ["/windowfix"]);

    internal static readonly HelpTopic PotionDutyOnly = new(
        "仅限副本内自动喝药",
        "限制自动用药的地点，避免在野外或城镇消耗恢复药。",
        [
            "先开启「缺血时自动使用恢复药」，再勾选此项。只勾选地点限制不会开始用药。",
            "依据游戏的副本状态判断。副本内脱战后仍可能喝药，施法、剧情和过图期间暂停。",
        ]);

    internal static readonly HelpTopic CabinetModified = new(
        "收藏带附加状态的装备",
        "允许收藏柜自动收纳带有染色、投影、魔晶石、队徽或精炼度的物品。收藏后这些状态可能丢失。",
        [
            "在「道具与收纳 → 收藏柜」启用自动收藏，才可更改这个选项。",
            "想保留附加状态时，请在打开收藏柜前取消勾选。已装备或登记在职业套装中的物品仍会跳过。",
        ],
        Scope: "关闭自动收藏会暂停全部收纳，并保留此项选择。重新开启前请检查设置。");

    internal static readonly Dictionary<string, HelpTopic> TranslationOptions = new(StringComparer.Ordinal)
    {
        ["BossMod"] = new(
            "BossMod 界面汉化",
            "翻译已核对的设置、循环选项与跟随状态，保留原插件的命令和预设名称。",
            [
                "在「插件汉化 → 界面汉化」勾选 BossMod，打开 BossMod 设置核对文字。",
                "更新后若有英文残留，点击「重新检查兼容性」，展开未匹配项目核对。未经核对的方法保留原文。",
            ],
            Scope: "汉化不会开启自定义连招，也不会修复 BossMod 自身的热键栏警告。"),
        ["WrathCombo"] = new(
            "WrathCombo 界面汉化与补译",
            "同一个开关控制职业配置、自动循环等界面文字和简体中文资源补译。",
            [
                "将卫月语言设为简体中文，再在「插件汉化 → 界面汉化」勾选 WrathCombo。",
                "打开常用职业页检查效果。调试页第一次打开时才加载对应文字。原有技能设置与按键绑定保持不变。",
            ]),
        ["Questionable"] = new(
            "QST 任务插件补译",
            "为 Questionable 的简体中文词典补充已收录的界面用语。",
            [
                "在「插件汉化 → 简中补译」勾选 QST / Questionable，再打开任务插件。",
                "原插件已提供的译文优先。若个别文本仍为旧内容，可重新打开对应窗口。",
            ]),
        ["AutoHook"] = new(
            "AutoHook 钓鱼界面补译",
            "为 AutoHook 补充已核对的简体中文资源，保留原插件的钓鱼配置。",
            [
                "在「插件汉化 → 简中补译」勾选 AutoHook，在钓鱼设置里检查补译。",
                "新版本的原文发生变化时，工具箱会跳过对应词条。可重新检查兼容性。",
            ]),
        ["CharacterPanelRefined"] = new(
            "Character Panel Refined 补译",
            "为角色面板插件补充缺失的简体中文资源。",
            [
                "在「插件汉化 → 简中补译」勾选 Character Panel Refined，重新打开角色面板查看。",
                "右侧只统计工具箱补充的文字。原插件已翻译的内容不计入补译数量。",
            ]),
    };

    internal static readonly HelpTopic Translations = new(
        "插件汉化与重新检查兼容性",
        "管理 BossMod 和 WrathCombo 的界面汉化，以及 QST、AutoHook 和 Character Panel Refined 的简中补译。",
        [
            "输入 /windowfix，打开「插件汉化」。在插件名称上悬停可查看已接入的版本。",
            "在「界面汉化」勾选 WrathCombo，同时启用职业配置、自动循环、自定义技能等界面汉化和预设补译。WrathCombo 跟随卫月语言，请在卫月中选择简体中文。调试页首次打开时单独加载。",
            "补译保留插件已有的中文。关闭开关后恢复原文，缓存的文字可能需要重开窗口或重载插件才会刷新。",
            "目标插件重新加载后会自动检查。也可以点击「重新检查兼容性」。出现「查看未匹配项目」时可展开查看跳过的内容。",
        ],
        Scope: "目标插件加载后生效。「原生中文」和「预留接口」仅作说明。界面方法和补译条数只统计已收录的内容。",
        Commands: ["/windowfix"]);

    internal static readonly HelpTopic Potions = new(
        "自动喝药",
        "在背包中选择能有效恢复 HP 的药。默认关闭，启用后在战斗外也可能用药。",
        [
            "在「道具与收纳 → 自动喝药」勾选开关。需要限制使用地点时，再勾选「仅限副本内自动喝药」。",
            $"按每瓶药的预计回复量计算，至少利用 {AutoPotionPlanner.MinimumUsefulPercent}% 才会使用。例如预计回复 1000 HP 的药，要缺少至少 {10 * AutoPotionPlanner.MinimumUsefulPercent} HP 才会考虑。",
            "优先选能回满且溢出最少的药。都无法回满时选回复量最大的，回复量相同时优先普通品质。",
        ],
        Scope: "施法、过图、剧情、技能排队或动作锁定期间暂停。");

    internal static readonly HelpTopic Dresser = new(
        "投影柜整理",
        "取回可收藏的装备，并用背包中的合适部件新建或补齐投影套装。",
        [
            "先留出背包空位，准备幻象棱晶。在「道具与收纳 → 投影柜」启用后打开投影柜。",
            "工具箱按可收藏物品表尝试取回散件和套装部件。取出前不会检查收藏柜是否已有同款。",
            "其余符合条件、不可收藏的部件可收纳为套装，每件消耗一个幻象棱晶。查看本页状态了解完成情况。",
        ],
        Scope: "取出的物品留在背包。要继续收藏，请另开收藏柜。");

    internal static readonly HelpTopic Cabinet = new(
        "收藏柜自动收藏",
        "直接打开收藏柜时，从背包和兵装库中挑选符合条件的装备。",
        [
            "在「道具与收纳 → 收藏柜」启用后打开收藏柜。工具箱会跳过已装备、职业套装登记和耐久不足的装备。",
            "默认跳过带附加状态的装备。同款中有受保护的装备时，其他同款也可能跳过。",
        ],
        Scope: "额外勾选「也收藏会清除装备附加状态的物品」可能清除染色、投影、魔晶石、队徽和精炼度。要保留这些状态，请关闭第二项。");

    internal static readonly HelpTopic Session = new(
        "启动时跳过开屏并点击开始",
        "随游戏启动时尝试略过片头，在标题画面点击一次「开始」。",
        [
            "在「维护 → 启动与退出」开启，下次随游戏启动时生效。选角和登录提示仍由你处理。",
            "启动时按住 Shift 可取消本次操作。工具箱仅在启动后的前 60 秒尝试操作。",
        ],
        Scope: "若由 Daily 等其他插件跳过开屏，请避免重复启用。");

    internal static readonly HelpTopic ExitCountdown = new(
        "确认退出游戏后跳过倒计时",
        "在非休息区亲自确认「退出游戏」后，尝试跳过退出读秒。退出确认仍会保留。",
        [
            "在「维护 → 启动与退出」单独开启。选择「返回标题画面」时沿用游戏流程。",
            "如果仍有倒计时，先看该选项下的状态提示，再确认当前场景允许退出。",
        ],
        Scope: "战斗、副本、排队、PvP、过图、剧情或无法识别退出确认时，保留游戏原流程。");

    internal static readonly HelpTopic Idle = new(
        "防挂机登出",
        "通过向游戏窗口模拟按键来尝试重置闲置计时。",
        [
            "在「维护 → 防挂机登出」启用。登录后约每 10 秒检查一次，检测到闲置超过 30 秒且未按 Ctrl 时，模拟短按左 Ctrl 约 0.2 秒。",
            "如发现快捷键受到影响，关闭此项。需要了解效果时可在卫月日志搜索「防挂机登出」。",
        ],
        Scope: "默认关闭。无法防止网络中断或服务器断开连接。");

    internal static readonly HelpTopic IconsAuto = new(
        "自动补齐缺失图标",
        "偶尔有已安装插件在卫月安装器里显示空白图标。开启后，工具箱会定期查找缺失图标并尝试补齐。",
        [
            "打开「维护 → 插件图标」，勾选「自动补齐缺失图标」。首次使用时默认开启，之后会记住你的选择。",
            "首次加载后约 20 秒检查一次，之后约每 5 分钟检查一次。手动重新开启时，约 5 秒后开始检查。",
            "查看该区的补图、跳过及失败数量。想立即检查，可以直接点「补齐缺失图标」。",
        ],
        Scope: "优先使用本地图标，必要时联网读取清单中的 HTTPS 图标。GitHub 原始文件下载失败时可能尝试 gh.atmoomen.top 镜像。仅填充安装器图标缓存。",
        Commands: ["/iconfix on", "/iconfix off", "/iconfix status"]);

    internal static readonly HelpTopic IconsFill = new(
        "补齐缺失图标",
        "当卫月安装器的已安装插件列表里有空白图标时，立即检查一次。",
        [
            "在「维护 → 插件图标」点「补齐缺失图标」，或在聊天框输入 /iconfix now。",
            "优先读取本地图标，必要时联网读取清单中的 HTTPS 图标。GitHub 原始文件下载失败时可能尝试 gh.atmoomen.top 镜像。",
            "完成后在按钮下方看补图、跳过和失败数量。0 个补图可能表示目前没有可补的缺失图标。",
        ],
        Scope: "只为缺失图标的已安装插件补图。修改过开发插件的本地图标时，用同一页的「重读开发插件本地图标」刷新缓存。/iconfix status 会把状态写到卫月日志，本页也会显示最近结果。",
        Commands: ["/iconfix now", "/iconfix status"]);

    internal static readonly HelpTopic IconsReload = new(
        "重读开发插件本地图标",
        "修改了开发插件的本地图标文件后，让卫月安装器重新读取它，更新已经缓存的旧图标。",
        [
            "先保存开发插件目录里的图标文件，再到「维护 → 插件图标」点「重读开发插件本地图标」。",
            "查看本页的「已重新读取」数量，再到卫月安装器确认显示效果。",
            "在工具箱配置目录查看 installer-icon-report.json。报告记录图标尺寸、检查结果和错误类型，省略本机路径和插件缓存标识。",
        ],
        Scope: "通过本地文件更新安装器已识别的开发插件图标。普通已安装插件缺图时用「补齐缺失图标」。",
        Commands: ["/windowfix icons"]);

    internal static readonly HelpTopic RepoAuto = new(
        "自动重试失败的仓库",
        "适合经常遇到插件仓库因网络波动加载失败的情况。工具箱会按间隔检查卫月报告的失败仓库。",
        [
            "打开「维护 → 插件仓库」，勾选「自动重试失败的仓库」。首次使用时默认关闭，之后会记住你的选择。",
            "自动检查间隔约 30 秒，每次选择一个可重试的失败仓库。持续失败时会逐步延长等待，最长约 15 分钟。",
            "通过本页状态或聊天命令查看尝试次数和最近结果。偶尔遇到失败时，也可以只点「立即检查并重试」。",
        ],
        Scope: "只重试卫月已配置且加载失败的仓库。不会添加插件源，也无法修复插件创建实例时的错误。关闭后停止后续重试，已开始的请求可能稍后完成。",
        Commands: ["/repoauto on", "/repoauto off", "/repoauto status"]);

    internal static readonly HelpTopic RepoRetry = new(
        "立即检查并重试",
        "网络恢复后，立即尝试重新加载一个失败的插件仓库。",
        [
            "在「维护 → 插件仓库」点「立即检查并重试」，或输入 /repoauto now。",
            "如果显示「卫月正在刷新仓库」或已有重试进行中，等它完成再检查。显示「没有需要重试的仓库」时，当前没有失败项。",
            "按钮下方会显示本次尝试次数和最近结果。出现异常时可以在卫月日志里查看细节。",
        ],
        Scope: "手动操作在自动重试关闭时也可用。每次操作最多启动一个仓库重试，处理完后可继续检查其他失败项。",
        Commands: ["/repoauto now", "/repoauto status"]);

    internal static readonly HelpTopic Squadron = new(
        "自动隐藏分队号令栏",
        "在出现冒险者分队号令栏的场景里隐藏这排按钮，让出屏幕空间。",
        [
            "在「维护 → 分队号令栏」勾选「自动隐藏分队号令栏」。首次使用时默认关闭，之后会记住你的选择。",
            "进入会出现分队号令栏的场景后查看本页状态。显示「未检测到」表示当前没有找到这一栏。",
            "需要显示号令栏时，取消勾选或输入 /squadronhide off。此时由游戏决定这排按钮是否显示。",
        ],
        Scope: "只作用于冒险者分队的号令栏界面。状态里会区分工具箱已隐藏、游戏未显示和隐藏失败。",
        Commands: ["/squadronhide on", "/squadronhide off", "/squadronhide status"]);

    internal static readonly HelpTopic Positional = new(
        "身位诊断与 CSV 日志",
        "把战斗中的站位和支持技能的身位结果写到 CSV，便于在战斗后复盘。记录开关与「战斗 → 近战自动身位」相互独立。",
        [
            "每次加载后默认关闭记录。输入 /ppmon on 开始本次记录，输入 /ppmon off 暂停。启用后会记录时间、游戏内坐标和技能，targetId 用本次加载期间的代号表示。",
            "输入 /ppmon status 查看开关、记录器状态、身位事件计数、丢弃行数和最近事件。",
            "在卫月插件配置目录打开 LocalToolkit/events.csv。MOVE 是战斗中约每 0.5 秒记录的一次站位，POS 是读取支持技能的伤害回报时记录的事件。",
            "zone 给出正面、侧面或背面，angleDeg 是相对目标朝向的角度，dist 是平面距离。POS 的 success 为 1 表示识别到成功标记，为 0 表示这条回报没有识别到成功标记。",
            "要开始一份干净的复盘，先复制想保留的记录，再输入 /ppmon clear 并等待聊天框提示已清空。也可以先暂停记录，以免紧接着写入新行。",
        ],
        Scope: "只有武士的「月光」和「花车」会生成 POS 结果。MOVE 无目标时显示 none，POS 无法取得位置时显示 unknown。/ppmon off 仅暂停本次记录。清空命令重写当前 events.csv 并保留表头，约 8 MiB 时轮转到 events.previous.csv。",
        Commands: ["/ppmon on", "/ppmon off", "/ppmon status", "/ppmon clear"]);
}

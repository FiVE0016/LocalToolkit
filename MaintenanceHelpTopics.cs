namespace LocalToolkit;

internal static class MaintenanceHelpTopics
{
    internal static readonly HelpTopic Translations = new(
        "插件汉化",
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
        "启动与退出",
        "减少开屏和退出时的等待。两项可在「维护 → 启动与退出」分别关闭。",
        [
            "随游戏启动时，在最初 60 秒内尝试跳过开屏并点击一次「开始」。按住 Shift 可取消本次操作。选角和登录提示仍由你处理。",
            "在非休息区亲自确认「退出游戏」后，工具箱尝试跳过退出读秒。返回标题画面沿用游戏流程。",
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
            "要查具体插件读取失败的原因，可以在工具箱配置目录查看 installer-icon-report.json，或者在卫月日志里查报告路径。",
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
        "把战斗中的站位和支持技能的身位结果写到 CSV，便于在战斗后复盘。",
        [
            "工具箱每次加载时默认开始记录。输入 /ppmon off 可以暂停，输入 /ppmon on 可以继续。",
            "输入 /ppmon status，查看记录开关、战斗结果记录器状态、身位事件计数、丢弃行数、最近事件以及当前日志的完整路径。",
            "用表格软件打开该路径的 events.csv。MOVE 是战斗中约每 0.5 秒记录的一次站位，POS 是读取支持技能的伤害回报时记录的事件。",
            "zone 给出正面、侧面或背面，angleDeg 是相对目标朝向的角度，dist 是平面距离。POS 的 success 为 1 表示识别到成功标记，为 0 表示这条回报没有识别到成功标记。",
            "要开始一份干净的复盘，先复制想保留的记录，再输入 /ppmon clear 并等待聊天框提示已清空。也可以先暂停记录，以免紧接着写入新行。",
        ],
        Scope: "只有武士的「月光」和「花车」会生成 POS 结果。MOVE 无目标时显示 none，POS 无法取得位置时显示 unknown。/ppmon off 仅暂停本次记录。清空命令重写当前 events.csv 并保留表头，约 8 MiB 时轮转到 events.previous.csv。",
        Commands: ["/ppmon on", "/ppmon off", "/ppmon status", "/ppmon clear"]);
}

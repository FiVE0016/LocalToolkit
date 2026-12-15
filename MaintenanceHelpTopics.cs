namespace LocalToolkit;

internal static class MaintenanceHelpTopics
{
    internal static readonly HelpTopic Translations = new(
        "插件汉化",
        "单独管理 BossMod 中文界面，并给已经使用简体中文的插件补充遗漏文字。",
        [
            "输入 /windowfix，打开「插件汉化」。在插件名称上悬停可查看已接入的版本。",
            "勾选需要的中文界面或补译。关闭后恢复原插件提供的文字，已打开的窗口可能需要重新打开。",
            "插件更新后工具箱会自动检查。也可以点击「重新检查兼容性」，展开未匹配项目查看保留原文的内容。",
        ],
        Scope: "目标插件加载后生效。「原生中文」和「预留接口」仅作说明。界面方法和补译条数只统计已收录的内容。",
        Commands: ["/windowfix"]);

    internal static readonly HelpTopic IconsAuto = new(
        "自动补齐缺失图标",
        "偶尔有已安装插件在卫月安装器里显示空白图标。开启后，工具箱会定期查找缺失图标并尝试补齐。",
        [
            "打开「维护 → 插件图标」，勾选「自动补齐缺失图标」。首次使用时默认开启，之后会记住你的选择。",
            "首次加载后约 20 秒检查一次，之后约每 5 分钟检查一次。手动重新开启时，约 5 秒后开始检查。",
            "查看该区的补图、跳过及失败数量。想立即检查，可以直接点「补齐缺失图标」。",
        ],
        Scope: "定期检查已安装插件的缺失图标。已有图标会跳过，远程补图失败时会延长再次尝试的间隔。",
        Commands: ["/iconfix on", "/iconfix off", "/iconfix status"]);

    internal static readonly HelpTopic IconsFill = new(
        "补齐缺失图标",
        "当卫月安装器的已安装插件列表里有空白图标时，立即检查一次。",
        [
            "在「维护 → 插件图标」点「补齐缺失图标」，或在聊天框输入 /iconfix now。",
            "工具箱优先读取插件的本地图标。本地图标缺失或无效时，会尝试插件清单中的远程图标地址。",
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
        Scope: "检查范围是已配置且被卫月标记为加载失败的仓库。取消勾选后停止安排后续自动重试，正在进行的检查可能稍后完成。",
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
        Scope: "目前只有武士的「月光」和「花车」会生成 POS 结果。目标位置不可读时，站位会显示 unknown。清空命令只重写当前 events.csv 并保留表头。日志达到约 8 MiB 时会轮转到 events.previous.csv，较早版本留下的超限日志可在 events.legacy.csv 查找。",
        Commands: ["/ppmon on", "/ppmon off", "/ppmon status", "/ppmon clear"]);
}

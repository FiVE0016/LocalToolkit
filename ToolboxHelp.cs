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
    internal static readonly HelpTopic BossPvpTarget = new(
        "PvP 时暂停 BossMod 自动选敌",
        "进入 PvP 后暂停 BossMod 自动选敌，防止它切换或清空你的主目标。离开后恢复原规则。",
        [
            "与手动目标优先、PvP 按键选敌、自动循环开关相互独立。保留游戏手动选敌、焦点目标和 BossMod 自动移动。",
            "BossMod 里的自动选敌按钮仍显示你保存的设置。请在「战斗 → BossMod 联动」查看本次 PvP 的接入状态。",
        ]);

    internal static readonly HelpTopic BossLoginFollow = new(
        "登录后让 BossMod 跟随自己",
        "在 BossMod 识别角色后选择跟随自己（#0），启用内置 AI。自动躲避还需要开启 BossMod 的移动。",
        [
            "每次登录只处理一次。已选择队友会保留，之后手动更换或停用跟随都不会被改回。进入 PvP 时暂缓执行。",
            "关闭此项会停止下次自动跟随。要立即停用 AI，请在 BossMod 跟随下拉框里选「已停用」。",
        ],
        Commands: ["/vbmai follow slot1"]);

    internal static readonly HelpTopic TargetPriority = new(
        "手动目标优先",
        "把手动选中的敌人或队友交给已接入的自动循环。没有锁定时，循环仍可自行选择技能对象。",
        [
            "打开「战斗 → 手动目标优先」并启用，保留你在循环插件中已经开启的自动循环。状态显示「空目标自动循环」时，已适配的循环可以向技能传入对象，游戏仍保持空主目标。",
            "用鼠标、游戏选敌按键或手柄软选后确认，状态会显示所锁定的对象。手动改选会立即转移锁定。需要时可以点「锁定当前目标」或输入 /targetpriority lock。",
            "锁敌时，可用的单体攻击集中在该敌人。锁队友时，可用的单体治疗集中在该队友。若需同时自动选敌，可开启「选中队友时优先支援并继续攻击」。",
            "已适配的副本脚本可能指定另一个对象。工具箱先尝试直接把对象传给该次技能。如果游戏需要实际选中，工具箱才尝试临时选中，并在该次施放请求返回后恢复你的锁定或空主目标。",
            "Lifestream 传送和 QST 执行任务时可以暂时选中水晶、任务 NPC 或任务目标。活动结束后，同一场景内会恢复之前的手动目标或空选中。换区或换角色时会清除旧目标记录。",
            "锁定的敌人持续脱战或主目标持续丢失时，自动解除锁定并恢复空目标循环。短暂丢失和其他插件借用目标期间会继续保留记录。",
            "按游戏的取消目标键、点「解除锁定」或输入 /targetpriority release 解除锁定。游戏自己的受击选敌开关可以单独设置。",
        ],
        Scope: "适用于已接入的 WrathCombo 和 BossMod PvE 循环。职业、技能、治疗阈值和开打条件由原插件决定。自身技能和范围效果按游戏规则处理。AutoDuty 的部分开怪和交互步骤需要持续选中对象，请留意路线进度。",
        Commands: ["/targetpriority on", "/targetpriority off", "/targetpriority lock", "/targetpriority release", "/targetpriority status"]);

    internal static readonly HelpTopic PartySupport = new(
        "选中队友时优先支援并继续攻击",
        "保留选中的小队成员，攻击技能由 PvE 自动循环另选敌人。",
        [
            "在「战斗 → 手动目标优先」开启手动目标优先和此项。手动选中一名存活的小队成员，状态栏会显示「队友支援」。",
            "治疗职业按原循环的治疗阈值和技能设置优先治疗该队友。没有合适的治疗时继续攻击。复活、驱散和范围技能保留原目标规则。",
            "其他职业在战斗中会主动尝试可用的单体支援技能，例如干预、原初的勇猛、至黑之夜、极光和苏生之炎。可能消耗魔力、忠义或与自身防御共享的冷却。舞者已有舞伴时不会主动改绑。",
            "队友超出技能距离或被遮挡时跳过该次支援。取消目标或改选敌人恢复原选敌方式。不会替你开启循环或解除收刀暂停。",
        ],
        Scope: "仅适用于已接入的 WrathCombo 和 BossMod PvE 自动循环。新开关默认关闭，不接管手动按键。",
        Commands: ["/targetpriority status"]);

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
        Scope: "移动与咏唱协调、手动目标优先、收刀暂停、危险位移技能拦截和 PvP 按键选敌共用内置技能接口。若独立版 MovementCastCoordinator 正在运行，工具箱会让出控制。以下命令仅在内置接口已接入时由工具箱提供。",
        Commands: ["/castcoord status", "/castcoord on", "/castcoord off"]);

    internal static readonly HelpTopic MeleePositionals = new(
        "近战自动身位协调",
        "把 WrathCombo 预测的侧面或背面需求交给 BossMod，在躲避机制和保持攻击距离的同时尽量满足身位。",
        [
            "在 WrathCombo 开启当前近战职业的单体循环，确认 BossMod 已允许自动移动。无需开启 BossMod 的职业输出循环。",
            "进入「战斗 → 近战自动身位」，勾选「启用近战自动身位协调」，确认下方已勾选当前职业。首次使用时总开关默认关闭。",
            "在 PvE 战斗中选中需要身位的敌人。查看本页状态，确认是否收到预测或正在等待移动条件。WrathCombo 无法确定下一招时可能没有预测。",
            "你手动移动、其他插件正在寻路，或工具箱因视线受阻而接近目标时，会暂停身位调整。真北生效、敌人没有身位要求或正在攻击你时，也会暂停。",
        ],
        Scope: "技能仍由 WrathCombo 选择，实际路线由 BossMod 规划。优先避开已识别的机制，身位可能无法满足。请留意未识别的危险，必要时手动走位。");

    internal static readonly HelpTopic MeleePositionalSolo = new(
        "未选中目标时自动跟随唯一敌人的身位",
        "需要先开启近战自动身位。未选中目标时，可跟随 WrathCombo 正在攻击的唯一敌人调整站位，不改变游戏目标。",
        [
            "默认勾选。BossMod 只识别到一个可攻击的敌人、该敌人已进入战斗且 WrathCombo 的身位预测与其一致时才生效。",
            "选中队友、多敌或借用目标期间让出控制。因机制或自动循环丢失目标时，唯一敌人稳定 150 毫秒后会重新检查。手动取消的目标默认跳过，可在下方单独开启。",
            "页面会区分 BossMod 候选、手动取消、WrathCombo 暂无预测和预测目标不一致。只有一个敌人也可能暂时没有需要身位的技能。",
            "游戏数据标为全向或当前无需身位的目标会跳过。地形限制导致侧背不可达时，仍由 BossMod 规划安全路线。",
        ]);

    internal static readonly HelpTopic MeleePositionalIncludeCleared = new(
        "手动取消的目标也参与身位判断",
        "默认关闭。需要开启近战自动身位和「未选中目标时自动跟随唯一敌人的身位」。",
        [
            "开启后，即使你主动取消了目标，只要目标栏为空、该敌人是唯一可攻击的候选且稳定至少 150 毫秒，工具箱就会重新检查 WrathCombo 的身位预测。",
            "只影响身位判断，不会重新选中或锁定敌人。手动移动、选中其他目标、出现多个候选或需要躲避机制时仍会让行。",
            "战斗中可以随时切换。关闭后，本场已手动取消且尚未重新选中的目标会再次被跳过。",
        ]);

    internal static readonly HelpTopic MeleePositionalsInAutoDuty = new(
        "AutoDuty 运行期间协调身位",
        "决定跑本时是否继续把 WrathCombo 的身位预测交给 BossMod。",
        [
            "勾选后，AutoDuty 运行期间也可以协调身位。需要让 BossMod 负责战斗移动。",
            "如果已有其他插件在跑本时安排身位，可以取消勾选。AutoDuty 结束后，仍按总开关和职业选择处理。",
        ]);

    internal static readonly HelpTopic MeleePositionalLead = new(
        "身位调整时机",
        "设置距离身位技能还有几个公共冷却周期（GCD）时开始考虑换位。",
        [
            "默认选「提前 1 个 GCD」，仅在下一次公共冷却技能有身位要求时开始调整。",
            "经常来不及换位时可选提前 2 或 3 个 GCD。实际提前量取决于 WrathCombo 何时能预测到该技能。若换位过早或过于频繁，请调回 1。",
        ]);

    internal static readonly HelpTopic MeleePositionalBuffer = new(
        "身位边界余量",
        "设置 BossMod 在侧面与背面的分界线内侧优先留出多少距离。",
        [
            "默认选 0.5 米。目标稍微转向就丢身位时，可以尝试 1.5 米或 3 米。",
            "想减少来回移动时可以选 0 米。此时允许贴着边界站位，仍会考虑身位要求。",
        ],
        Scope: "余量只影响站位偏好，不能扩大技能攻击距离。");

    internal static readonly HelpTopic MeleePositionalJobs = new(
        "自动身位适用职业",
        "分别选择需要协调身位的近战职业。",
        [
            "默认勾选武僧、龙骑士、忍者、武士、钐镰客和蝰蛇剑士。取消勾选某个职业后，使用该职业时暂停调整。",
            "职业选择只影响工具箱的身位协调。各职业的循环和真北设置仍由 WrathCombo 管理。",
        ]);

    internal static readonly HelpTopic AutoAoePosition = new(
        "群攻自动站位",
        "在 PvE 中，根据 WrathCombo 预计使用的群攻技能，让 BossMod 在安全路线上选择能覆盖更多优先目标的位置。",
        [
            "先启用 WrathCombo 自动循环和 BossMod 自动移动，再到「战斗 → 群攻自动站位」勾选开关。此项默认关闭，支持 AutoDuty 的 Passive 模式。",
            "遇到一群敌人时，可在本页查看站位判断。工具箱会估算以自身为中心的圆形攻击和已适配的扇形、直线攻击能覆盖多少敌人。以目标为中心的溅射攻击不会触发换位。",
            "手动移动、读条或需要躲避机制时，群攻站位会让行。手动锁定后使用单体循环、两名敌人时切换单体循环也会暂停群攻站位。",
        ],
        Scope: "工具箱只向 BossMod 提供站位偏好，不改选敌、施法或移动预设。敌人移动和技能伤害衰减都会影响结果，命中更多敌人不保证总伤害最高。");

    internal static readonly HelpTopic CliffGuard = new(
        "悬崖保护",
        "检查 PvE 副本中的地面移动。即将越过已知外沿或走向探测到的悬空处时停止这次平移。通常只在战斗中生效。",
        [
            "在「战斗 → 悬崖保护」开启总开关。默认只拦截没有检测到手动输入的移动。走向场内和沿边移动仍可进行。",
            "神龙三种难度会按当前台面切换边界。梦幻和幻巧战下层按地图编号检查已碎地板，裂纹格仍可走。完整识别时显示 9/9，未识别到地板时只检查外沿。爬尾、上背和换台离开台面时暂停。各难度单独适配，完整列表见项目说明中的「悬崖保护」。",
            "禁忌城邦玛哈的奥兹玛主场地在开战前也会检查圆环内外缘和三座相连的平台。离开主场地或击败奥兹玛后停止检查。",
            "状态栏会提示当前副本是否受支持。遇到持续试图越界的路线，请暂停对应的自动移动插件或手动调整路线。",
        ],
        Scope: "仅检查经过普通步行接口的输入。绕过这个接口的移动、强制击退、传送、未适配的破洞、断板和阶段缩圈不在保护范围。帧率、延迟和惯性都会影响结果。");

    internal static readonly HelpTopic CliffGuardOutOfCombat = new(
        "非战斗时也生效",
        "开战前和脱战后继续检查已登记边界或可探测的地面，收刀时也生效。默认关闭，需先启用悬崖保护。",
        [
            "只勾选此项时，保护范围延伸到非战斗时的自动地面移动。要检查手动移动或位移技能，请分别勾选对应选项。",
            "未勾选时通常只在战斗中生效。玛哈奥兹玛的主场地仍在开战前保护。",
        ],
        Scope: "仅限已确认的平台。切图、过场、骑乘、死亡和强制改变移动方向时暂停。需要从边缘离开时，可临时关闭保护。");

    internal static readonly HelpTopic CliffGuardProbe = new(
        "探测前方地面和位移落点",
        "默认随悬崖保护启用。在讨伐歼灭战、大型任务等副本中，即使没有登记场地边界，也会检查前方是否有地面。",
        [
            "先确认脚下是实地，再向下探测 6 米。走路会复核前方和侧面。位移技能会复核落点及两侧。",
            "开战前、手动移动、位移技能仍分别受各自开关控制。若副本需要主动跳下高台，可以临时关闭本项。关闭后仍检查已登记的场地边界。",
            "神龙与玛哈奥兹玛使用各自的多层场地规则。缇坦妮雅两种难度在首领离场时仍检查四条边界。",
        ],
        Scope: "无法区分安全落差与致死落差。下方有碰撞地面、强制击退或传送时可能无法拦截。");

    internal static readonly HelpTopic CliffGuardManual = new(
        "同时拦截手动移动",
        "勾选后，键盘、手柄、双鼠标键和自动跑也参与外沿检查。",
        [
            "此选项默认关闭，依赖悬崖保护总开关。手动和插件输入同时出现时，工具箱优先按手动输入处理。",
            "拦截仅针对当前朝外的一步，不锁定人物或视角。需要主动出界时请先关闭此项。",
        ]);

    internal static readonly HelpTopic CliffGuardDash = new(
        "拦截危险位移技能",
        "预测已适配技能的落点。确认落在平台外或神龙梦幻与幻巧战下层已碎格时，拒绝这次技能请求。",
        [
            "开启悬崖保护后可独立勾选，对手动和自动发出的技能请求都生效。无需勾选手动移动保护。",
            "按朝向位移的技能每帧预测落点。危险时暂时禁用，转向或移动至落点安全后解除。按键或排队时检查，实际执行时再检查一次。不会重置冷却。",
            "目标突进和远离目标的后跳按目标位置判断，地面指定技能在选定地点后检查。落点不明确时放行。",
            "状态栏会报告最近被拦截的技能编号。使用独立版移动与咏唱协调时，工具箱的内置技能接口会让出控制。",
        ],
        Scope: "方向受其他插件或技能效果临时调整时，预测可能不准。不会阻止敌人强制位移。仅检查落点，不检查位移途中经过的缺口。");

    internal static readonly HelpTopic CliffDashDirections = new(
        "位移方向判断",
        "选择按朝向位移的技能，再指定它实际会往哪边移动。每个技能单独保存，选回自动即可恢复该技能的默认判断。",
        [
            "自动按技能原方向计算，例如回避跳跃按角色后方 15 米。不会自动读取其他插件的改向设置。",
            "角色前方和后方以角色面朝方向为准。镜头前方指沿镜头看向的方向，镜头后方指朝镜头所在的一侧移动。",
            "若其他插件让回避跳跃朝镜头看向的方向跳，请选镜头前方。选的是最终位移方向，无需再把后跳反转一次。无法读取镜头时按技能原方向判断。",
        ],
        Scope: "只改变落点预测，不控制角色转向。目标突进、远离目标、移动输入和地面指定类技能沿用各自的判断。选错方向可能漏拦或误拦。");

    internal static readonly HelpTopic PvpTargeting = new(
        "按键时选择有效血量最低的敌人",
        "开启后，按下需要敌方目标的 PvP 攻击技能时，默认在射程内、视线可达的敌人中选择预计有效血量最低的一个。此项默认关闭。",
        [
            "全职业都能使用原生攻击键。使用 WrathCombo 自定义单体输出键时，需要先启用当前职业的 PvP 连击。",
            "当武僧自定义单体键推荐轻身步法且身边有可以攻击的敌人时，优先使用就绪的普通连击。直接按轻身步法仍沿用原行为。",
            "没有选中敌人或当前敌人超出射程时，也可以直接按键。工具箱只为这次技能指定敌人。目标栏原来为空就保持为空，已有主目标也会保留。",
            "使用 WrathCombo 单体输出键时，会根据本次要攻击的敌人重新判断推荐技能。想自己指定攻击对象可开启「优先攻击当前选中的有效敌人」，想配合小队可开启「跟随队友集火」。",
            "工具箱结合剩余 HP、护盾和已识别的减伤、易伤状态估算有效血量。残血但正在防御的敌人可能排在其他人后面。职业减伤、临时治疗和延迟都可能影响判断。",
        ],
        Scope: "只为本次按键选敌，不连续出招。宏、治疗和地面指定技能沿用原行为。狼狱停船场仅选择木人。");

    internal static readonly HelpTopic PvpPreferSelected = new(
        "优先攻击当前选中的有效敌人",
        "勾选后，按键选敌和自动循环都会优先攻击当前选中且能打到的敌人。默认关闭。",
        [
            "需要集火时，先选中要攻击的敌人。只要这次技能能打到它，就算其他敌人的有效血量更低，也会优先攻击它。",
            "这项设置优先于「跟随队友集火」。当前目标无效、超出射程或视线受阻时，按已启用的集火和有效血量规则选敌。",
            "关闭时，技能可能打向其他敌人。无论是否勾选，工具箱都不会切换或清空目标栏里的主目标。",
        ],
        Scope: "单独勾选不会开启按键选敌或自动循环。");

    internal static readonly HelpTopic PvpFocusFire = new(
        "跟随队友集火",
        "让按键选敌和自动循环优先攻击本小队最近集中攻击的敌人。默认关闭。",
        [
            "过去 2 秒内，每名队友只计入最近一次有效单体伤害的目标。同一人连续攻击多次也只算一人，你自己的攻击不计入。",
            "排除无敌、超出技能射程或视线受阻的敌人，优先攻击被最多队友命中的敌人。人数相同或没有有效记录时按有效血量等原有规则选择。",
            "敌人开启普通防御时，只有能穿透防御的技能仍优先集火。",
            "同时勾选「优先攻击当前选中的有效敌人」时，能打到你选中的有效敌人就先打它。",
        ],
        Scope: "需开启按键选敌或自动循环。只影响技能的攻击对象，不切换主目标。狼狱木人练习不使用集火规则。");

    internal static readonly HelpTopic PvpStartEnabled = new(
        "登录或重载时开启 PvP 自动循环",
        "在「PvP → 职业 → 全职业通用」开启后，登录角色或重新加载工具箱时自动打开总开关。新配置默认关闭。",
        [
            "这项设置会保存。更改后从下次登录或重载起生效，当前总开关可用 /ltpvp on 或 /ltpvp off 调整。",
            "手动暂停后，切图、重新排队和进入新对局都不会自行开启。下次登录或重载时按保存的设置执行。",
            "仅在适用的 PvP 场景执行循环，狼狱停船场还需开启木人练习。若允许收刀输出，进入射程就可能主动开战。",
        ]);

    internal static readonly HelpTopic PvpRotation = new(
        "PvP 自动循环总开关",
        "在「PvP」页勾选总开关或输入 /ltpvp on 后，工具箱会自动选敌和施放技能。默认需要拔刀。可在「职业 → 全职业通用」设置登录或重载时自动开启。",
        [
            "正式对局默认使用「全职业自动技能」，按游戏当前可用的技能独立选技。关闭此项后，原有职业专用模式需要在 WrathCombo 1.0.4.29 开启对应的 PvP 连击和自定义单体输出键。",
            "点击「复制总开关宏」，在游戏中创建一个宏，把复制的 /ltpvp toggle 粘贴到正文，再将宏拖到热键栏。每点一次切换面板上的同一个总开关。收刀设置只影响开启后的行为。",
            "循环自带选敌，无需另开按键选敌。工具箱会根据本次要攻击的敌人判断技能是否适用。目标栏为空时保持为空，已有主目标时也不会切换。",
            "推荐技能不适合施放时，尝试其他候选或已就绪的基础攻击。若一直未出招，可查看本页状态和卫月日志。工具箱会限制同类失败提示的记录频率。",
            "战士常规连击接续重劈、凶残裂和暴风斩，原初的解放期间改用裂石飞环。根据预备状态接续狂魂、尽毁、混沌旋风和原初的怒震。纷争前线可单独关闭主动献身。",
            "进入战斗后，循环还会依次检查净化、防御、自愈和补充技能。各项可以单独设置。全职业自动技能开启时，连按普通输出键优先执行自动循环。",
            "防御、死亡、切图或骑乘时暂停。开启「收刀时也自动循环」后，收刀无法暂停。要停止循环，请关闭总开关或输入 /ltpvp off。输入 /ltpvp status 可查看状态。",
        ],
        Scope: "游戏照常处理施放时的转向。全职业自动技能可触发位移。骑士、战士和召唤师可分别关闭自动极限技。召唤师还可单独关闭自动彗星。机工士开启全部攻击后可自动放置炮塔和使用魔弹射手。狼狱木人练习需要另行勾选。",
        Commands: ["/ltpvp on", "/ltpvp off", "/ltpvp toggle", "/ltpvp status", "/ltpvp stats", "/windowfix quick"]);

    internal static readonly HelpTopic PvpAllSkills = new(
        "全职业自动技能",
        "默认开启。正式 PvP 对局中，打开自动循环总开关后，工具箱独立选技，无需 WrathCombo 单体键给出推荐。",
        [
            "可自动使用战士的猛攻、蛮荒崩裂和骑士的调停等位移技能。PvP 不适用副本悬崖拦截，可能突进敌群或离开安全位置。",
            "会根据战况支援队友、使用骑士的卫护或消耗极限槽施放极限技。卫护期间可能替队友承受伤害。",
            "连按普通输出键时，自动循环优先。净化、防御、自愈和各职业的专用选项仍按你的设置执行。",
            "关闭本项可恢复原有职业专用模式。此时请在 WrathCombo 开启当前职业的 PvP 连击和自定义单体输出键。要停止全部自动操作，请关闭总开关或输入 /ltpvp off。",
        ],
        Scope: "主面板与战斗小窗共用此设置。设置会保存，登录时是否启动由「登录或重载时开启 PvP 自动循环」决定。本项不影响狼狱木人练习和 PvE。");

    internal static readonly HelpTopic PvpWhileSheathed = new(
        "收刀时也自动循环",
        "允许所有职业的 PvP 自动循环在收刀时继续工作。默认关闭。开启后即使没有选中敌人，靠近有效目标也可能主动开战。",
        [
            "本项会保存。总开关可以在登录时自动开启，也可以用 /ltpvp on 手动开启。",
            "收刀时沿用当前选敌和手动优先设置，目标栏为空时仍保持为空。进入战斗后，已启用的生存和补充技能也能在收刀时使用。",
            "开启本项后，收刀不会暂停循环。要停止自动操作，请关闭 PvP 自动循环总开关或输入 /ltpvp off。",
        ],
        Scope: "不改变 PvE 收刀暂停。狼狱停船场仍须勾选「允许自动循环攻击狼狱木人」，仅攻击木人。");

    internal static readonly HelpTopic PvpMachinistAllAttacks = new(
        "机工士自动使用全部攻击技能",
        "允许机工士 PvP 自动循环根据战况从全部攻击技能中选择。默认关闭。开启后可能消耗极限槽或击退敌人。",
        [
            "先启用当前加载的 PvP 自动循环。工具箱会按技能状态和施放时机补充常规攻击，也会判断何时引爆野火。",
            "魔弹射手按约 1.5 秒后的血量预估能否击倒，考虑近期回血和集火时的连续掉血。不会限制移动，也无法预知对方突然防御。",
            "霰弹枪可用于近身自保、将敌人向水晶圈外推或收尾。前方仅一名敌人时才估算双击。尽量避免击退正被集火或处于野火连段中的非致命目标。",
            "估算主目标和可能被波及敌人的击退路径。如果可能把圈外敌人推入或推过水晶圈，会尝试换目标或跳过霰弹枪。扇形范围和路径为估算。",
            "炮塔评估 30 米内的敌人，落点不超过 25 米，优先用 5 米作用半径覆盖战术水晶和交战人群。结合近期移动方向判断敌人是否会离开，暂时没有合适落点时保留技能。",
            "想自己掌握极限技、击退和炮塔的使用时机时，关闭本项即可。常规自动循环可以继续使用。",
        ],
        Scope: "设置会保存。仅影响机工士 PvP 自动循环。冲刺和军用圣灵药可另行设置。");

    internal static readonly HelpTopic PvpSealRockStableIcon = new(
        "稳定尘封秘岩单体键图标",
        "默认开启。尘封秘岩内的 WrathCombo 单体输出键固定显示当前职业的基础攻击图标。",
        [
            "固定图标只用于辨认按键，无法用它判断下一招或 Wrath 的暂停状态。",
            "按键和自动循环仍即时选技，冷却和剩余次数照常更新。",
            "机工士还需开启职业页的「稳定单体键图标」。关闭本项可在尘封秘岩恢复即时显示。",
        ],
        Scope: "适用于 WrathCombo 1.0.4.29。独立于自动循环开关，不修改 WrathCombo 设置。");

    internal static readonly HelpTopic PvpMachinistStableIcon = new(
        "稳定机工士 PvP 单体键图标",
        "过滤 WrathCombo 单体键上短暂出现的机工士技能图标。默认开启。",
        [
            "尘封秘岩还需开启「稳定尘封秘岩单体键图标」。其他 PvP 地图的图标稳定约 0.18 秒才显示。按键和自动循环仍即时选技。",
            "无需重新拖放按键。关闭本项可恢复即时显示，其他职业、原生技能和群攻键不受影响。",
        ],
        Scope: "仅在 PvP 使用 WrathCombo 1.0.4.29 自定义单体输出键时生效。本项独立于自动循环开关。");

    internal static readonly HelpTopic PvpSummonerLimit = new(
        "召唤师自动使用极限技",
        "默认开启。极限槽满后，根据小队血量和敌人分布选择召唤技能与落点。",
        [
            "多名小队成员血量较低时，优先使用不死鸟召唤，为范围内的队员恢复体力。",
            "敌人聚集时，可使用龙神召唤攻击该区域。两种召唤共用极限槽，想自己安排施放时机可关闭本项。",
        ],
        Scope: "设置会保存。仅在召唤师开启 PvP 自动循环并参加对战时生效。狼狱木人练习不触发。");

    internal static readonly HelpTopic PvpSummonerComet = new(
        "召唤师自动使用彗星",
        "默认开启。彗星的咏唱持续 2.5 秒，期间无法移动或中断。需要随时走位时可单独关闭本项。",
        [
            "在纷争前线或烈羽争锋中选用彗星，并开启「使用部分大规模战场职能技」。工具箱不会替你更换职能技。",
            "只有站定、判断当前安全且敌人聚集时才尝试施放。咏唱期间敌人仍可能靠近或离开落点。",
        ],
        Scope: "设置会保存。仅在召唤师开启 PvP 自动循环并参加大规模对战时生效。关闭本项不影响自动召唤或其他职能技。");

    internal static readonly HelpTopic PvpPaladinLimit = new(
        "骑士自动使用列阵",
        "默认开启。正式 PvP 对局中，骑士进入战斗且极限槽已满时，工具箱根据自身和小队成员的血量判断是否使用列阵。",
        [
            "自身血量不超过 40% 时尝试列阵。即使自身血量更高，15 米内至少有两名其他存活的小队成员血量不超过 50% 时也会尝试列阵。已有列阵或神圣领域的队员不计入人数。",
            "开启「全职业自动技能」时也可自动调停和卫护。关闭后，两者留给手动操作，列阵后的信念之剑、真理之剑和英勇之剑按 WrathCombo 的连段设置接续。",
        ],
        Scope: "设置会保存。狼狱木人练习不触发自动列阵。想自己掌握列阵时机时，关闭本项即可。");

    internal static readonly HelpTopic PvpWarriorLimit = new(
        "战士自动使用原初的怒号（极限技）",
        "默认开启。正式对局中，战士进入战斗、极限槽已满且 12 米内有可攻击目标时，工具箱会判断是否使用原初的怒号。",
        [
            "近战缠斗、敌人防御、自身血量较低或多名敌人聚集时，会尝试施放。原初的解放持续 15 秒，期间无法使用防御。",
            "手选和集火优先级不变。尽量朝能覆盖更多敌人或正在防御的敌人的方向施放。怒号先提高体力上限，稍后才回血。常规自动操作会短暂等待效果结算，危险血量仍可自愈。",
            "关闭此项可自己决定极限技时机。手动施放后，循环仍可按预备状态接续原初的怒震。",
        ],
        Scope: "设置会保存。狼狱木人练习不触发自动怒号。猛攻和蛮荒崩裂是否自动使用取决于「全职业自动技能」。");

    internal static readonly HelpTopic PvpWarriorFrontlinePull = new(
        "战士在纷争前线主动献身",
        "默认开启。5 米内没有可攻击目标时，可用献身将 5 米外、15 米内的敌人拉近，可能主动开战。",
        [
            "需要开启工具箱的自动循环。关闭「全职业自动技能」时，还需在 WrathCombo 开启战士 PvP 连击、自定义单体输出键和献身。",
            "即使尚未进入战斗或未使用蛮荒崩裂，也可直接献身拉人。跳过正在防御、免疫控制或已眩晕的敌人。",
            "关闭此项后，献身恢复原有施放时机。此设置不影响猛攻和蛮荒崩裂。",
        ],
        Scope: "设置会保存。仅影响纷争前线，不修改 WrathCombo 设置。");

    internal static readonly HelpTopic PvpPractice = new(
        "允许自动循环攻击狼狱木人",
        "在狼狱停船场练习时，允许自动循环选择木人。默认关闭。",
        [
            "先启用当前职业的 WrathCombo PvP 连击和自定义单体输出键，再勾选本项、开启自动循环。默认在木人附近拔刀后开始，开启「收刀时也自动循环」后靠近木人也可能开始。",
            "只想手动测试时，开启按键选敌即可，无需开启本项或自动循环。",
        ],
        Scope: "狼狱停船场的选敌范围限于木人，不选择其他玩家。本项保留设置，练习时仍需打开自动循环总开关。");

    private const string PvpCombatOnly = "设置会保留。仅在 PvP 自动循环开启且处于战斗中时生效。默认需要拔刀，勾选「收刀时也自动循环」后收刀时也能使用。防御期间暂停出招。";

    internal static readonly HelpTopic PvpAutoPurify = new(
        "自动净化",
        "受到眩晕、沉默、冻结或自然的奇迹影响时，优先尝试净化。默认开启。",
        [
            "每次需要 2000 MP，附近没有敌人时也能使用。其他异常状态不会触发此项。",
            "净化优先于自动防御和自愈。想手动保留净化时可取消勾选。",
        ],
        Scope: PvpCombatOnly);

    internal static readonly HelpTopic PvpAutoGuard = new(
        "自动防御",
        "自身 HP 降到设定比例时尝试使用防御。默认关闭。",
        [
            "勾选后可以调节「防御触发血量」，默认值为 25%。还可以单独开启「血量骤降时提前防御」。",
            "循环先检查净化，再检查防御和自愈。无论如何进入防御状态，循环都会等到防御结束后再出招。",
            "眩晕或诱惑期间等待控制解除，净化仍优先。若游戏明确拒绝本次防御且提示当前状态无法使用，最快 0.2 秒后重新检查。2 秒内只缩短一次等待。",
        ],
        Scope: PvpCombatOnly);

    internal static readonly HelpTopic PvpGuardThreshold = new(
        "防御触发血量",
        "按自身剩余 HP 占最大 HP 的比例判断。默认 25%，可调范围为 5% 至 50%。",
        ["开启「自动防御」后拖动滑块，松开时保存。数值越高，越早尝试防御。"],
        Scope: PvpCombatOnly);

    internal static readonly HelpTopic PvpBurstGuard = new(
        "血量骤降时提前防御",
        "需要先开启「自动防御」。近 1 秒内净损失至少 20% 的最大 HP，且当前剩余 HP 不超过 55% 时，尝试提前使用防御。默认关闭。",
        [
            "例如 1 秒内从 75% 降到 55% 就满足条件。如果途中受到治疗，按治疗后的净掉血量判断。",
            "原有「防御触发血量」仍然有效。即使掉血较慢，降到设定比例时也会尝试防御。",
        ],
        Scope: PvpCombatOnly);

    internal static readonly HelpTopic PvpAutoRecuperate = new(
        "自动自愈",
        "自身 HP 降到设定比例时尝试使用自愈。默认开启，每次需要 2000 MP。",
        [
            "无需选中敌人，附近没有敌人时也能自愈。勾选后可以调节「自愈触发血量」。",
            "循环优先检查净化和已开启的自动防御。自愈只恢复自己的 HP，不为队友施放治疗。",
        ],
        Scope: PvpCombatOnly);

    internal static readonly HelpTopic PvpHealThreshold = new(
        "自愈触发血量",
        "按自身剩余 HP 占最大 HP 的比例判断。默认 65%，可调范围为 10% 至 90%。",
        ["开启「自动自愈」后拖动滑块，松开时保存。调高数值可以更早自愈，也可能更快消耗 MP。"],
        Scope: PvpCombatOnly);

    internal static readonly HelpTopic PvpAutoAbilities = new(
        "补充职业能力技",
        "根据职业、状态和施放时机补充已适配的能力技。默认开启。",
        [
            "例如机工士的分析、武僧的金刚极意和金刚转轮。技能就绪时还需要满足对应的使用条件。",
            "战士在 WrathCombo 开启群山隆起后，可在 6 米内尝试穿插。该技能消耗当前体力的 10%。群山隆起和混沌旋风会检查边缘敌人是否正在离开。",
            "关闭后，工具箱停止额外补充能力技。WrathCombo 原有的技能推荐不受影响。",
        ],
        Scope: PvpCombatOnly);

    internal static readonly HelpTopic PvpAutoRole = new(
        "使用部分大规模战场职能技",
        "在大规模战场中，尝试使用你已选择、当前可施放且工具箱已适配的职能技。默认开启。",
        [
            "请先在游戏中选择职能技，工具箱不会替换你的选择。只支持部分技能。",
            "战士在纷争前线和烈羽争锋中可按实际装备使用铁壁、暴怒或全力挥打。全力挥打会击退敌人，优先对正在防御的目标使用。",
            "在纷争前线和烈羽争锋选用速度之星后，战斗中可穿插使用，没有攻击目标时也可触发。已有速度之星增益时不会重复施放。水晶冲突不开放此技能。",
            "召唤师选用彗星后，还需开启「召唤师自动使用彗星」。彗星咏唱持续 2.5 秒，期间无法移动或中断。",
            "猛击和锐眼追击会等到预计能击倒目标时再尝试施放。护盾、减伤和治疗都可能影响实际结果。",
        ],
        Scope: PvpCombatOnly);

    internal static readonly HelpTopic PvpSealRockMount = new(
        "尘封秘岩移动时自动上坐骑",
        "只在尘封秘岩生效。移动中，水平距离 100 米内没有存活敌方玩家时才尝试上坐骑。",
        [
            "以游戏客户端已加载的玩家为准。正好 100 米、隔墙、骑乘中或暂时不可选中的敌人也会阻止自动骑乘。队友和倒地的敌人不影响。",
            "在「PvP → 生存 → 移动与休整」开启。骑乘时可保存当前坐骑，未指定或未解锁时用随机坐骑。",
            "优先处理保命和可用攻击。骑乘受限时可按原设置补冲刺。刚下坐骑后 3 秒不自动上坐骑，前 1 秒不补普通冲刺。",
            "不会自动下坐骑。骑乘请求与随后确认的骑乘状态单独统计，不计入技能次数。",
        ],
        Scope: "遵循 /ltpvp 总开关与收刀设置。仅按游戏允许的时机提交骑乘。");

    internal static readonly HelpTopic PvpAutoSprint = new(
        "移动时自动补充 PvP 冲刺",
        "默认开启。自动循环开启后，在对战任务里移动且没有合适的攻击目标时，尝试使用普通冲刺。",
        [
            "极速冲刺由场地提供，工具箱不会自动寻路拾取。结束后仍在移动、没有可攻击目标且未处于普通冲刺或速度之星状态时，再尝试补冲刺。",
            "射程内敌人被遮挡时，持续 0.8 秒仍无法攻击才补冲刺。没有合适敌人时不额外等待。",
            "已有普通冲刺时不重复施放，避免主动取消。攻击、治疗和防御优先，游戏可能在使用其他技能时取消冲刺。",
        ],
        Scope: "遵循自动循环总开关和收刀设置。无需进入战斗。狼狱停船场和 PvE 不受本项影响。");

    internal static readonly HelpTopic PvpAutoElixir = new(
        "站定且附近无敌人 1 秒后使用军用圣灵药",
        "默认开启。对战中缺少 HP 或 MP 时，站定且周围 25 米没有存活的敌人，连续满足 1 秒后尝试施放。",
        [
            "只要移动或有敌人靠近就重新计时。墙后、防御中以及暂时无法选中的敌人也会检查。满血满蓝时不用。",
            "忽略已识别的战术水晶、木人、景山和黑陆行鸟的羽毛。仍会检查能造成伤害或控制的敌对机关。",
            "军用圣灵药需要咏唱 4.5 秒，受到敌人攻击可能中断。工具箱不会锁定移动，想取消时可直接移动。",
        ],
        Scope: "遵循 PvP 循环总开关和收刀设置。无需进入战斗。狼狱停船场和 PvE 不触发。");

    private const string TacticalScope = "在「PvP → 战术」设置。正式对局中由 PvP 自动循环总开关控制。";

    internal static readonly HelpTopic PvpExecute = new(
        "自动斩杀", "优先使用当前可用、预估首击能收掉目标的技能。",
        ["按目标血量、护盾、减伤和自身减益估算。保留手选优先、保命和支援优先级。只尝试直伤技能，回执确认不等于击杀。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpAvoidGuarded = new(
        "跳过防御中的敌人", "默认开启。敌人防御时仅使用能禁止、解除防御或预计可直接击倒目标的技能。",
        ["保留原初的怒号、陨石冲击、全力挥打、行列舞和暗夜游魂。仍需满足原有发动条件。",
         "按当前技能、体力、护盾和减伤逐次估算。钻头无视防御，已有分析时才按双倍威力计算。其他技能仍需独立判定，无法估算时跳过。",
         "只影响工具箱的自动攻击和自动选敌。手动指定目标施放技能、支援队友不受影响。对其他目标使用范围技能时仍可能波及该敌人。"],
        Scope: "在「PvP → 战术 → 斩杀与生存」设置。");

    internal static readonly HelpTopic PvpPredictGuard = new(
        "多人集火时提前防御", "根据近期命中、锁定人数和剩余血量，提前检查防御。",
        ["需开启「自动防御」。例如近 1.2 秒有 3 名敌人打中自己且血量不高于 85%，即使未到原来的血量线也会尝试防御。保留净化优先。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpFastCadence = new(
        "优化技能衔接", "临近读条、动作锁或公共冷却结束时提前复查。",
        ["实际解锁后才出招。保留技能队列、手动操作和重复提交保护。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpSmartFocus = new(
        "智能集火", "同一目标刚被多个队友单体命中时优先跟进。",
        ["需开启「跟随队友集火」。按不同队友计数，重复命中不会叠加。目标不可攻击时继续找其他目标。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpSmartBurst = new(
        "爆发时机", "趁对方刚结束防御、用过净化或正被集火时优先高伤技能。",
        ["优先已变化的短时技能，保留公共冷却与穿插顺序。没有爆发机会时正常出招。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpSmartLimit = new(
        "极限技时机", "根据职业条件选择能发挥极限技作用的目标。",
        ["例如忍者优先半血以下目标，武士识别自己的标记，骑士遭多人攻击时可提前列阵。保留各职业开关与满槽检查。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpEnemyWatch = new(
        "观察敌方技能", "显示附近敌方最近使用防御、净化、极限技距今多少秒。",
        ["三项可以来自不同对手。未观测到时显示未知。不能用来推断对方剩余冷却或极限槽。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpRetreat = new(
        "撤退提示与突进保护", "低血量且处于劣势时提示撤退，暂缓主动突进和拉人。",
        ["保留后撤和支援技能。方向仅根据附近敌我分布计算，不检查墙壁或悬崖，不自动走位。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpRadar = new(
        "战场雷达", "默认北朝上，显示 100 米内已加载的敌友和自己的朝向。",
        ["内圈跟随职业雷达射程。仅绘制附近存活玩家，不显示姓名。地图与实际地形可能有高度差。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpTacticalHud = new(
        "显示战术浮层", "正式对局中显示雷达、敌方技能和危险提示。",
        ["锁定位置时鼠标可穿透。关闭浮层不会停止循环或修改其他战术选项。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpRadarLayout = new(
        "雷达大小与位置", "缩放雷达、拖动并锁定位置，设置固定朝向或跟随镜头。",
        ["解锁后可自由拖动雷达，允许部分或全部移出屏幕。也能拖动位置数值，或按住 Ctrl 并点击数值直接输入。负数和超过 100% 的位置都能保存。锁定后鼠标穿透。",
         "找不到雷达时点击「雷达移回屏幕中央」，只重设位置，保留大小、朝向和锁定状态。",
         "固定角度决定雷达上方指向。跟随视角时以镜头前方为上方，无法读取镜头时使用原固定角度。白色箭头始终表示角色朝向。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpRadarRange = new(
        "职业雷达射程", "统一增减各职业的基础射程，或为选中的 PvP 职业独立设置 1～100 米。",
        ["统一增减按各职业基础攻击射程加减米数。统一归零保留独立设置。开启独立设置会保存所选职业现在的距离，关闭后重新跟随统一增减。",
         "恢复本职业默认射程仅重置所选职业。统一增减不为零时，该职业会独立保持基础射程。恢复全部默认会清空所有独立射程并把统一增减归零。",
         "默认采用该职业的 PvP 基础攻击距离。内圈人数按平面距离统计，提醒计入碰撞范围和视线。不会改变技能射程、自动选敌或撤退判断。"], Scope: TacticalScope);

    internal static readonly HelpTopic PvpRadarSound = new(
        "敌人进入射程时提醒", "在正式对局中，有敌人进入当前职业的雷达射程时播放提示音。",
        ["需要开启 PvP 总开关、战场雷达和战术浮层。按职业设置的距离和视线判断，不考虑技能冷却。",
         "默认坦克和近战 5 米，舞者 15 米，其余职业 25 米。设定值大于技能射程时可提前提醒。",
         "同时进入的敌人只响一次，间隔至少 2 秒。持续留在范围内不会重复响。可选 1～16 号游戏提示音，试听与实战使用同一音效。"], Scope: TacticalScope);

    internal static readonly HelpTopic[] TacticalTopics =
    [
        PvpExecute, PvpAvoidGuarded, PvpPredictGuard, PvpFastCadence, PvpSmartFocus, PvpSmartBurst,
        PvpSmartLimit, PvpEnemyWatch, PvpRetreat, PvpRadar, PvpTacticalHud, PvpRadarLayout, PvpRadarRange, PvpRadarSound,
    ];

    internal static readonly HelpTopic PvpStats = new(
        "本场或上一场自动循环统计",
        "输入 /ltpvp stats 或展开 PvP 页的统计栏，查看工具箱尝试、确认、拒绝、未确认、命中人次和伤害。",
        [
            "本地拒绝表示提交失败。游戏拒绝需要 BossMod 7.5.8.25 提供事件。未确认包括取消读条和回执缺失。",
            "循环检查按次数统计。同一次停顿可能被检查多次，推荐变化、重新选敌和图标变化均不代表已施放技能。",
            "按造成正伤害的目标人次计数。自己的炮塔伤害归入放置技能，野火爆炸归入野火。没有记录到的持续伤害不计入。",
            "战士的原初的怒号不直接造成伤害。极限槽旁单独显示收到禁防效果的敌方人次，以及已收到效果回执的次数和已确认的自动怒号次数。怒震单独计算伤害。",
            "极限槽显示采样期间的峰值和累计满槽时间。军用圣灵药显示需要恢复时最长连续安全站定时间和每种判断的检查次数。同一段移动会被多次检查，实际施放请看技能表的确认次数。",
        ],
        Scope: "只统计工具箱自动提交的对战技能。狼狱练习不计入。结算或离场时写入卫月日志，面板保留最近一场至下次加载。",
        Commands: ["/ltpvp stats"]);

    internal static readonly HelpTopic WrathPvpMonkFix = new(
        "修复武僧单体连击键空白",
        "在 PvP 页开启。仅针对 WrathCombo 1.0.4.29 的武僧 PvP 自定义单体输出键，默认关闭。",
        [
            "使用前请在 WrathCombo 启用武僧 PvP 爆发连击和自定义单体输出键。使用游戏原生的梦幻斗舞连击键时无需开启。",
            "打完豹袭崩拳后，凤凰舞会赋予红莲神髓。此时 Wrath 可能把自定义按键本身当作技能返回，导致这一键空白。",
            "补丁让这个按键继续走 Wrath 原有的连击判断。梦幻斗舞可用时按键即可打出，技能的冷却和施放条件仍然生效。",
            "到狼狱停船场用木人练习时可检查这一步。取消勾选即可撤销补丁，不需要重启游戏。",
        ],
        Scope: "不改 WrathCombo 文件和配置，不自动施放技能。版本或连击逻辑不匹配时跳过补丁。");

    internal static readonly HelpTopic JobGaugesBehindUi = new(
        "职业量谱置底",
        "当职业量谱与其他游戏界面重叠时，尝试让其他界面显示在量谱上方。",
        [
            "在「战斗 → 职业量谱置底」勾选「将职业量谱放在其他游戏界面下方」。首次使用时默认关闭。",
            "切换到有职业量谱的职业，打开一个与量谱重叠的游戏窗口，查看显示顺序和本页状态。需要停止调整时取消勾选。",
        ],
        Scope: "仅调整游戏原生职业量谱。插件绘制的量谱和单独控制显示顺序的特殊界面可能不受影响。");

    internal static readonly HelpTopic QuickPanelOnTop = new(
        "快捷面板置顶",
        "尝试将原生快捷面板放到消息窗口上方。旧版测试期间出现过原因未明的闪退，新方式尚待实机验证，建议暂时保持关闭。",
        [
            "「战斗 → 快捷面板置顶」中的「尝试将快捷面板放在消息窗口上方」默认关闭。可与职业量谱置底分别设置。",
            "使用 /快捷面板 打开原生面板。确认双方层级符合要求后，仅尝试升一层，后续只读复查。取消勾选或卸载时会尝试恢复原层级。",
        ],
        Scope: "只调整快捷面板本体，不抢焦点，不改热键栏、面板设置页或 Daily Routines 的锁定与翻页设置。系统弹窗、更高层界面和卫月窗口仍可能遮挡面板。");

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
        "仅在非战斗状态下移动时自动使用可用的冲刺。",
        [
            "在「战斗 → 盾姿与冲刺」开启自动冲刺。技能排队、动作锁定或施法期间会等待。",
            "站着不动或战斗中会保留冲刺。持续移动时，冷却结束后也会自动使用。",
        ]);

    internal static readonly HelpTopic SheathedSprint = new(
        "仅在收刀状态下自动冲刺",
        "限制自动冲刺的施放时机，拔出武器时保留冲刺。",
        [
            "先开启 PvE 自动冲刺，再勾选此项。此时还需收刀，非战斗时移动才会触发。",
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

    internal static readonly (string Title, HelpTopic[] Topics)[] Sections =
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
            WindowHelpTopics.CornerButtonHoverOnly,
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
            TargetPriority, PartySupport, ManualLock, TargetDeathRelease, SingleTarget, TwoEnemies,
        ]),
        ("战斗 · BossMod 联动", [BossPvpTarget, BossLoginFollow]),
        ("战斗 · 近战自动身位",
        [
            MeleePositionals, MeleePositionalSolo, MeleePositionalIncludeCleared, MeleePositionalsInAutoDuty,
            MeleePositionalLead, MeleePositionalBuffer, MeleePositionalJobs,
        ]),
        ("战斗 · 群攻自动站位", [AutoAoePosition]),
        ("战斗 · 悬崖保护", [CliffGuard, CliffGuardOutOfCombat, CliffGuardProbe, CliffGuardManual, CliffGuardDash, CliffDashDirections]),
        ("战斗 · 界面显示", [JobGaugesBehindUi, QuickPanelOnTop]),
        ("战斗 · 坦克与战斗目标",
        [
            WrathTankTarget, TankStance, Sprint, SheathedSprint, ReserveInvulnerability, InvincibleTarget, BlockedSight,
        ]),
        ("PvP · 选敌与自动循环",
        [
            PvpTargeting, PvpPreferSelected, PvpFocusFire, PvpRotation, PvpStartEnabled, PvpAllSkills, PvpWhileSheathed, PvpMachinistAllAttacks,
            PvpMachinistStableIcon, PvpSealRockStableIcon, PvpSummonerLimit, PvpSummonerComet, PvpPaladinLimit, PvpWarriorLimit,
            PvpWarriorFrontlinePull, PvpPractice,
        ]),
        ("PvP · 战术增强", TacticalTopics),
        ("PvP · 自动循环中的技能",
        [
            PvpAutoPurify, PvpAutoGuard, PvpGuardThreshold, PvpBurstGuard, PvpAutoRecuperate, PvpHealThreshold,
            PvpAutoAbilities, PvpAutoRole, PvpSealRockMount, PvpAutoSprint, PvpAutoElixir, PvpStats,
        ]),
        ("PvP · WrathCombo 兼容补丁", [WrathPvpMonkFix]),
        ("道具与收纳",
        [
            MaintenanceHelpTopics.MarketHover, MaintenanceHelpTopics.MarketSplitQuality,
            MaintenanceHelpTopics.Potions, MaintenanceHelpTopics.PotionDutyOnly, MaintenanceHelpTopics.PotionCombatOnly,
            MaintenanceHelpTopics.BestGearset, MaintenanceHelpTopics.Dresser,
            MaintenanceHelpTopics.Cabinet, MaintenanceHelpTopics.CabinetModified,
        ]),
        ("插件汉化", [MaintenanceHelpTopics.Translations, .. MaintenanceHelpTopics.TranslationOptions.Values]),
        ("插件速启", [MaintenanceHelpTopics.Launcher]),
        ("维护 · Daily Routines 兼容", [MaintenanceHelpTopics.DailyCompatibility]),
        ("维护 · 启动、退出与闲置", [MaintenanceHelpTopics.Session, MaintenanceHelpTopics.ExitCountdown,
            MaintenanceHelpTopics.DeveloperModeNotice, MaintenanceHelpTopics.Idle]),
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
        ToolboxUi.Reveal(topic);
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
                    ToolboxUi.Favorite?.Invoke(topic);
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
            ImGui.TextWrapped("用 /windowfix 打开工具箱。搜索功能、职业或命令可直达设置，点「?」查看说明或收藏。用 /windowfix quick 单独开关 PvP 战斗小窗。");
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

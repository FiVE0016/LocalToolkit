# 插件更新后的离线检查

坦克保护的计时、救援、伤害样本、护盾和普攻预测由 `WindowGroups` 验证。`PvpTargetData` 核对国服状态和四个无敌技能的自身目标条件。`PvpMonk` 检查 WrathCombo 单体治疗筛选，`Positionals` 检查 BossMod 两种单体治疗路径和按玩家位置过滤的单次死刑预报。

复活统一管理涉及三组测试。`WindowGroups` 检查旧开关迁移、初次读取、外部变更、跨重载保留和单项恢复。`PvpMonk` 用 WrathCombo 实际程序集检查手动复活键、自动复活选择与停用还原。`Positionals` 检查 BossMod 的治疗和法系复活分支、不同预设的例外、已有即刻和关闭状态。

在仓库根目录使用 PowerShell。先把变量换成本机正在使用的目录。测试只读取已安装的插件，界面测试在单独的进程中加载 DLL，不向游戏发送输入。

`MarketPrice` 离线检查国服范围、单价排序、品质分组、切换物品、缓存、限流和比价卡片布局。另可单独运行 `dotnet run --project .\tests\MarketPrice -c Release -- --live`，向 Universalis 查询上级恢复药与火之碎晶验证接口。联网检查仅用固定的公开物品编号。

`WindowGroups` 在内存中测试插件速启的左右点击、相邻区域拖动取消、单入口、停用与重载、组合窗口匹配，以及宽窄布局、主题恢复、搜索定位、收藏复制、职业预览、主窗与战斗小窗共用设置和战报表格。模拟点击只作用于测试上下文。`PvpTarget` 还覆盖骑士悔罪慢回执、圣盾阵延迟伤害归属和战士极限技、变换条件、范围判断及击退取舍。真实网络延时、技能方向和最终命中需要结合实战日志复核。

战士用例覆盖两局回放中四次怒号的确认与效果间隔、禁防人次去重、延迟回血时的自愈判断、慢回执后的战技节奏、临近过期的狂魂预备和射程边缘的移动样本。

```powershell
$launcher = Join-Path $env:APPDATA 'XIVLauncherCN'
$hooks = Join-Path $launcher 'addon\Hooks\26-12-18-02'
$plugins = Join-Path $launcher 'installedPlugins'
$boss = Join-Path $plugins 'BossMod\7.5.8.29'
$wrath = Join-Path $plugins 'WrathCombo\1.0.4.29'
$duty = Join-Path $plugins 'AutoDuty\0.0.0.407'
$qst = Join-Path $plugins 'Questionable\15.756.3.65'
$autoHook = Join-Path $plugins 'AutoHook\6.1.1.7'
$ar = Join-Path $plugins 'AutoRetainer\4.6.2.32'
$lazy = Join-Path $plugins 'LazyLoot\5.4.0.0'
$panel = Join-Path $plugins 'CharacterPanelRefined\1.8.6.1'
$env:DALAMUD_HOME = $hooks
dotnet build .\LocalToolkit.csproj -c Release
pwsh -NoProfile -File .\tests\CheckReleasePaths.ps1
$kit = Resolve-Path .\bin\Release\win-x64\LocalToolkit.dll
dotnet run --project .\tests\Compatibility -c Release -- $hooks "$boss\BossMod.dll" "$boss\BossMod.Autorotation.dll" "$wrath\WrathCombo.dll" "$duty\AutoDuty.dll"
dotnet run --project .\tests\BossModChinese -c Release -- $hooks $boss $kit
dotnet run --project .\tests\PluginLocalization -c Release -- $hooks $kit "$wrath\WrathCombo.dll" "$qst\Questionable.dll" "$autoHook\AutoHook.dll" "$panel\CharacterPanelRefined.dll" "$ar\AutoRetainer.dll" "$lazy\LazyLoot.dll"
dotnet run --project .\tests\WindowGroups -c Release -- $hooks $kit
dotnet run --project .\tests\PveAttack -c Release
dotnet run --project .\tests\PvpMonk -c Release -- $hooks "$wrath\WrathCombo.dll" $kit
dotnet run --project .\tests\MarketPrice -c Release
dotnet run --project .\tests\PvpTarget -c Release
$sqpack = Join-Path (Split-Path (Get-Process ffxiv_dx11 | Select-Object -First 1).Path) 'sqpack'
dotnet run --project .\tests\PvpTargetData -c Release -- $hooks $sqpack $kit
dotnet run --project .\tests\Positionals -c Release -- $hooks $boss $kit
dotnet run --project .\tests\JobGauges -c Release -- $hooks
dotnet run --project .\tests\CliffGuard -c Release
dotnet run --project .\tests\CliffDash -c Release
```

`PvpTarget` 还会验证魔弹射手的延迟与回血估算、炮塔落点、霰弹枪击退和单人双击、上一个技能尚未确认时的等待、自动技能统计、速度之星、冲刺状态切换及军用圣灵药的连续站定计时。额外覆盖炮塔的 30 米评估和 25 米落点限制、霰弹枪波及目标的击退路径、短暂遮挡下的冲刺等待、圣灵药对物件及机关的区分、极限槽采样和检查原因统计。`PvpTargetData` 核对国服技能、状态及大规模对战地图分类。实战还需要检查 /ltpvp stats 与战斗记录能否对应。

机工士用例覆盖钻头与普通攻击按防御状态反复改选、连按失败让行、炮塔独立检查和临时目标冲突。图标测试复现 20 毫秒内切换、持续 180 毫秒后更新、同键多槽及暂停。另在独立进程用空白 API 15 热键栏结构检查普通栏、十字栏与群攻键，关闭过滤后逐字节对照原始内容。实际游戏界面的刷新顺序仍需实战验证。

召唤师用例检查跳过自动突进后的技能顺序、召唤状态下的变换技能、毁绝预备、群攻范围及手选与集火优先级。国服数据检查核对山崩、螺旋气流的独立复唱组和公共冷却组，排除召唤兽技能和地面极限技。Wrath 绑定测试检查两项子预设名称与编号。

## 发布前的隐私检查

保留仓库根目录的 `Directory.Build.props`，它将 Release 调试信息中的源码目录映射为虚拟路径。构建后使用 PowerShell 7.2 或更高版本运行 `CheckReleasePaths.ps1`，检查主 DLL 的 CodeView、内嵌 PDB 文档名和 Source Link。可以用 `-Dll` 指定从安装包解出的 DLL。脚本只报告计数。

`WindowGroups` 还会用模拟窗口检查恢复日志，验证目标代号会随加载更换、未开启身位记录时不写文件、错误摘要不含路径，以及带参数的图标地址不转交镜像。不要将真实配置、诊断输出或测试目录的构建产物加入提交。

## 窗口组合

帮助测试检查每个说明主题是否恰好注册一次、每个可切换的汉化项是否有对应说明。在内存中展开所有分类核对正文，逐个模拟点击问号打开说明，再点击空白处关闭。

启动恢复测试用模拟插件和时钟检查常用窗口、上次的开关状态、启动与重载、重复入口、延迟加载和超时。退出测试覆盖短暂停画、全局隐藏、取消登出和卫月开始卸载后仍有渲染回调的情况。

隐藏测试检查实际绘制列表和鼠标命中结果。将多个窗口右下角叠在屏幕坐标 (19, 19)，模拟拖动，检查隐藏的窗口和子窗口是否仍能被拖大。独立视口测试用模拟平台记录副屏窗口的创建、隐藏和恢复。

多屏测试在两种模式下分别启动，模拟明确绑定游戏窗口的叠加层、普通窗口和左侧副屏窗口。拖出游戏再拖回，核对独立窗口数、游戏内独立数、总像素数、开关热切换和卸载还原。帧统计测试传入固定时间戳，验证每秒概况、约 5 秒的日志汇总、帧间隔峰值和各回调累计耗时。以上测试不测量实际游戏帧率。

测试使用卫月随附的 ImGui，在独立进程中创建模拟窗口，发送给测试窗口的点击和按键不会进入游戏。检查整组关闭与全部解除的确认、取消、Esc、卸载和原有直接关闭行为。窗口测试还覆盖最大化与无边框全屏的四角图标、多个组合、隐藏全部卫月窗口、负坐标工作区、3440×1440 布局和配置重载。测试不创建真实的跨屏系统窗口，实际多屏显示和系统层级仍需在游戏中确认。

## 战斗协作

用 `dotnet run --project .\tests\PveHpFloor -c Release` 检查锁血判断。模拟各类回执、1 点血和其他锁血线、血量结算延迟、多个目标、对象复用、清空和无后续命中时的复查，不调用真实技能。

`PveAttack` 检查职业普攻距离、手动接管、队友优先、清空后的等待、循环目标时效和普攻重试。`WindowGroups` 还验证独立保存开关，以及攻击和射击的伤害回执、去重和切换场景时旧回执失效。游戏内用「战斗 → 战斗目标」下方的实际普攻次数和伤害核对，统计包含手动开启的普攻。

测试空目标攻击时，`PvpTarget` 用模拟敌人检查 Wrath 临时目标、推荐失败、嵌套调用和异常清理。`PvpMonk` 会检查编译产物中 PvP 模块是否写入游戏目标，并对当前 WrathCombo 做两次独立绑定。实机可在狼狱停船场取消目标，先按自定义单体输出键，再单独测试自动循环。按键和自动循环分别在首次成功提交时记录目标栏是否为空，下一次框架更新再检查一次。还需结合木人的受击记录确认实际命中。

`PvpTarget` 模拟战士连续收到位移推荐、手动连击接续、连击超时和原初的解放等情况。它还检查队友集火计数、换人和过期、提前防御的净掉血窗口、回血与重置、自愈和防御阈值、可净化状态、职业及职能技、转向重试和基础攻击回退，也检查射程参考技能、护盾、减伤与破防、目标排序、普通连击替代和自动循环的暂停条件。`PvpTargetData` 读取国服游戏数据，逐职业核对 PvP 技能分类、职能限制、位移、极限技、武僧与战士的连击路线、战士变换技能和自身技能。游戏未运行时可直接将 `$sqpack` 设为游戏目录下的 `game\sqpack` 路径。两项测试均不发出游戏操作。实际视线、按键改选和自动施放需在游戏内另行验证。

`PvpMonk` 在独立进程中加载卫月的 Harmony 和 WrathCombo 1.0.4.29，检查两轮安装和撤销。只有武僧 PvP 自定义单体键在红莲神髓和豹袭崩拳条件同时满足时才转回原有连击判断。测试核对原始按键和其他分支是否保留，拒绝未知程序集，不执行真实游戏技能。游戏内可在狼狱停船场观察凤凰舞后下一次按键能否打出梦幻斗舞。

窗口测试模拟普通折叠、收进角落、隐藏全部和切换标签。它会核对标准按钮、按下后收起再松开、直接按坐标查询的统计行、子窗口和独立提示框，并检查无关窗口能否继续响应。测试手动将真实 ImGui 查询结果交给工具箱的过滤函数，不在游戏进程安装钩子。

套装测试使用合成的穿戴、装备栏和兵装库数据，检查职业水晶保留、背包排除、双戒、同装等 HQ、逐件确认和状态变化后中止。测试不会执行真实换装或更新游戏中的套装。

窗口测试还覆盖 Daily 副本提示共用同一窗口时的标题切换、加载占位、候选列表和选中状态，以及位移方向的独立保存和旧配置升级。悬崖测试使用国服神龙地板物件的原始坐标，复现两条战前手动越界路线、三次镜头改向后跳坠落、一次上层安全后跳和战斗中的北中破洞路径，分别核对非战斗、手动和位移选项。

`Positionals` 通过模拟输入和指定版本的 BossMod 检查身位提示、唯一敌人、全向判定、手动清除目标及下一帧清理。群攻用例比较圆形、扇形与直线技能在不同位置的实际评分，并检查技能过期、人数门槛、禁打目标、机制优先和目标保护。

`JobGauges` 核对原生量谱和快捷面板的名称、顺序、单次升层、消息窗口绘制顺序及恢复条件。设置 `DALAMUD_HOME` 后会额外用本机客户端结构模拟界面层级，不调整真实游戏界面。

新增副本时，核实每个难度的区域编号和转场路线。`CliffGuard` 会逐项核对区域表与代码，另用模拟轨迹检查普通与梦幻神龙的台面高度、爬尾放行、碎格与裂纹、重置、斜穿缺口和技能落点。玛哈用例覆盖奥兹玛主场地的圆环内外缘、三座平台、连接处以及两次坠落前的移动方向。

`CliffGuard` 检查[副本外沿表](CliffGuard/arenas.md)中每个区域的边界、手动与自动输入、朝向、帧间隔和技能落点。`CliffDash` 检查不同位移技能的方向、距离、碰撞圈、地面选点和信息缺失时的处理。离线测试不执行真实技能，不能验证游戏内回调顺序、实际位移距离或地形变化。

先确认插件实例仍由卫月加载。AutoDuty 的运行状态优先从公开接口获取，暂停、循环间隙、独立寻路助手按实际字段和枚举名补充判断。vnavmesh 移动前检查当前提供者、通道与路线，工具箱只停止能够确认归属的路线。QST 和 Lifestream 借用目标时同时核对活动状态和调用方。

对需要读写插件内部的功能，已测版本保留原验证路径。新版本分功能比较需要的方法及其参数、局部变量、分支、异常处理、常量、被引用成员。比较会忽略程序集编译标识和元数据行号。只读接口和公开配置还会单独检查字段、类型和枚举。报告中的 NEW 表示方法有差异，ERROR 表示无法完成检查。不要直接把输出复制进 VerifiedPluginMethods.cs，先复核变化影响和联动测试。方法指纹无法覆盖间接调用的所有行为。

## 插件汉化

输入 `/windowfix` 打开「插件汉化」。BossMod 和 WrathCombo 在「界面汉化」分组。WrathCombo 沿用旧的补译开关，简体中文时同时打开两层翻译。插件重载后，管理器会识别新实例并重新检查。若窗口缓存了旧文字，可以重新打开窗口或重载该插件。

WrathCombo 测试加载本机插件和卫月的 ImGui，在内存中创建测试环境。先核对常用界面，再模拟请求调试页。逐一检查已安装的界面方法、文字位置、控件标识、动态标签和自动循环选敌模式。调用原插件的语言切换和目标名称函数，验证简中、英文、繁中、日文及停用后的显示。使用英文线程验证未指定语言的新月岛资源仍能读取原有简中。

实际进入游戏后，在卫月日志搜索「WrathCombo 汉化」。1.0.4.29 正常加载后应显示常用界面 96/96，首次打开调试页后为 105/105。可对照「自定义技能」、暗黑骑士的「启用减伤」、自动循环的输出和治疗目标模式。选项当前值和技能绑定应保持原样。

### 骑士和召唤师 PvP

`PvpTarget` 模拟骑士的王权剑、赎罪剑和列阵后续、圣灵缺血量、列阵的队友距离及血量边界，还会检查召唤师的双极限技优先级、彗星职能槽与安全条件、站定时间、范围落点，以及召唤兽回执归属。`PvpTargetData` 核对国服技能表和连击、预备状态。`PvpMonk` 检查实际 WrathCombo 程序集的预设名称和编号。正式对局的选地、技能回执与取消读条仍需结合日志和回放复核。

离线检查使用卫月的程序集加载器和模拟的插件状态。测试逐项核对英文原文、简中补译、格式参数和其他语言，验证独立开关、旧设置、重新检查、卸载和第二轮加载。原插件更新后若已自行提供译文，测试会提示差异，应复核后移除过时词条。游戏内仍需结合卫月日志中的「插件汉化」和「BossMod 汉化」确认实际加载情况。

### Daily Routines 启动顺序

`PluginLocalization` 用模拟的插件列表检查延迟登记、未安装、停用超时、长时间安装后恢复、卸载清理，以及 Daily 就绪之前仅运行资源补译。测试不需要 Daily 的文件。

传入 LazyLoot 后还会检查页面名称、规则选项顺序、隐藏标识、指令解析和关闭后恢复原文。测试在内存中接收聊天与弹窗结果，对照翻译前后的分支、字段和原有调用，不会执行游戏掷骰。

游戏内验证时，在新进程中同时启用工具箱和 Daily。检查日志中 Daily 加载完成、工具箱允许联动和界面汉化接入的先后顺序，确认没有模块实例化错误，并在游戏中核对 Daily 的模块列表。测试安装与更新模式时，先勾选并重启，待 Daily 就绪后取消勾选。已经接入联动的会话不能用于验证首次加载。

### 添加适配

在 `PluginLocalization/PluginTranslationManager.cs` 中按插件内部名称登记。原生中文和预留接口只登记名称，没有加载回调。接入插件时为该项提供实现 `IPluginTranslation` 的适配器，仅处理当前实例，卸载时只撤销自己的改动。

标准语言资源可复用 `ResourceTranslation`，在 `PluginLocalization/插件内部名称.json` 中按资源类全名和键保存英文原文与简中译文。资源结构或原文变化时保留原文，已有中文优先。QST 的词典使用英文原文作键，只在已验证的独立语言组件中补充缺失项。加入新资源前核对格式参数、命令、控件标识和配置键，再用目标插件的实际文件测试。

### BossMod 中文界面

翻译文件随工具箱打包。labels.json 用于设置、说明和分类，options.json 用于循环选项，screens.json 按方法限制固定文字的替换范围。英文命令、配置键、用户预设及内部页签选择保持原样。未匹配的方法保留英文。

测试会在三个独立的 BossMod 加载环境中检查标签读取、跟随状态文字、选项显示、配置字段、页签选择及卸载恢复。测试不绘制实际界面。卫月日志中的「BossMod 汉化」记录本次安装和跳过的界面方法数。

同一个界面方法存在多个已核对的版本时，可在 screens.json 的同一条记录中用 AlternateHashes 列出其他指纹。只有比较过代码、显示位置和文字用途后才应加入。用 7.5.8.24、7.5.8.25、7.5.8.26、7.5.8.29 分别跑一次界面测试，确认 AI 跟随状态正常翻译，每版均只安装 80 个界面方法。`Positionals` 还在 .25、.26 和 .29 上用真实事件类型检查 PvP 拒绝码、绑定、卸载和重新接入。

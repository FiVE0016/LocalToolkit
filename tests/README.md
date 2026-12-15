# 插件更新后的离线检查

在仓库根目录使用 PowerShell。先把变量换成本机正在使用的目录。测试只读取已安装的插件，界面测试在单独的进程中加载 DLL，不向游戏发送输入。

```powershell
$launcher = Join-Path $env:APPDATA 'XIVLauncherCN'
$hooks = Join-Path $launcher 'addon\Hooks\26-12-12-01'
$plugins = Join-Path $launcher 'installedPlugins'
$boss = Join-Path $plugins 'BossMod\7.5.8.25'
$wrath = Join-Path $plugins 'WrathCombo\1.0.4.29'
$duty = Join-Path $plugins 'AutoDuty\0.0.0.403'
$qst = Join-Path $plugins 'Questionable\15.756.3.64'
$autoHook = Join-Path $plugins 'AutoHook\6.1.1.6'
$panel = Join-Path $plugins 'CharacterPanelRefined\1.8.6.1'
$env:DALAMUD_HOME = $hooks
dotnet build .\LocalToolkit.csproj -c Release
pwsh -NoProfile -File .\tests\CheckReleasePaths.ps1
$kit = Resolve-Path .\bin\Release\win-x64\LocalToolkit.dll
dotnet run --project .\tests\Compatibility -c Release -- $hooks "$boss\BossMod.dll" "$wrath\WrathCombo.dll" "$duty\AutoDuty.dll"
dotnet run --project .\tests\BossModChinese -c Release -- $hooks $boss $kit
dotnet run --project .\tests\PluginLocalization -c Release -- $hooks $kit "$wrath\WrathCombo.dll" "$qst\Questionable.dll" "$autoHook\AutoHook.dll" "$panel\CharacterPanelRefined.dll"
dotnet run --project .\tests\WindowGroups -c Release -- $hooks $kit
```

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

先确认插件实例仍由卫月加载。AutoDuty 的运行状态优先从公开接口获取，暂停、循环间隙、独立寻路助手按实际字段和枚举名补充判断。vnavmesh 移动前检查当前提供者、通道与路线，工具箱只停止能够确认归属的路线。QST 和 Lifestream 借用目标时同时核对活动状态和调用方。

对需要读写插件内部的功能，已测版本保留原验证路径。新版本分功能比较需要的方法及其参数、局部变量、分支、异常处理、常量、被引用成员。比较会忽略程序集编译标识和元数据行号。只读接口和公开配置还会单独检查字段、类型和枚举。报告中的 NEW 表示方法有差异，ERROR 表示无法完成检查。不要直接把输出复制进 VerifiedPluginMethods.cs，先复核变化影响和联动测试。方法指纹无法覆盖间接调用的所有行为。

## 插件汉化

输入 `/windowfix` 打开「插件汉化」。BossMod 和 WrathCombo 在「界面汉化」分组。WrathCombo 沿用旧的补译开关，简体中文时同时打开两层翻译。插件重载后，管理器会识别新实例并重新检查。若窗口缓存了旧文字，可以重新打开窗口或重载该插件。

WrathCombo 测试加载本机插件和卫月的 ImGui，在内存中创建测试环境。先核对常用界面，再模拟请求调试页。逐一检查已安装的界面方法、文字位置、控件标识、动态标签和自动循环选敌模式。调用原插件的语言切换和目标名称函数，验证简中、英文、繁中、日文及停用后的显示。使用英文线程验证未指定语言的新月岛资源仍能读取原有简中。

实际进入游戏后，在卫月日志搜索「WrathCombo 汉化」。1.0.4.29 正常加载后应显示常用界面 96/96，首次打开调试页后为 105/105。可对照「自定义技能」、暗黑骑士的「启用减伤」、自动循环的输出和治疗目标模式。选项当前值和技能绑定应保持原样。

离线检查使用卫月的程序集加载器和模拟的插件状态。测试逐项核对英文原文、简中补译、格式参数和其他语言，验证独立开关、旧设置、重新检查、卸载和第二轮加载。原插件更新后若已自行提供译文，测试会提示差异，应复核后移除过时词条。游戏内仍需结合卫月日志中的「插件汉化」和「BossMod 汉化」确认实际加载情况。

### Daily Routines 启动顺序

`PluginLocalization` 用模拟的插件列表检查延迟登记、未安装、停用超时、长时间安装后恢复、卸载清理，以及 Daily 就绪之前仅运行资源补译。测试不需要 Daily 的文件。

游戏内验证时，在新进程中同时启用工具箱和 Daily。检查日志中 Daily 加载完成、工具箱允许联动和界面汉化接入的先后顺序，确认没有模块实例化错误，并在游戏中核对 Daily 的模块列表。测试安装与更新模式时，先勾选并重启，待 Daily 就绪后取消勾选。已经接入联动的会话不能用于验证首次加载。

### 添加适配

在 `PluginLocalization/PluginTranslationManager.cs` 中按插件内部名称登记。原生中文和预留接口只登记名称，没有加载回调。接入插件时为该项提供实现 `IPluginTranslation` 的适配器，仅处理当前实例，卸载时只撤销自己的改动。

标准语言资源可复用 `ResourceTranslation`，在 `PluginLocalization/插件内部名称.json` 中按资源类全名和键保存英文原文与简中译文。资源结构或原文变化时保留原文，已有中文优先。QST 的词典使用英文原文作键，只在已验证的独立语言组件中补充缺失项。加入新资源前核对格式参数、命令、控件标识和配置键，再用目标插件的实际文件测试。

### BossMod 中文界面

翻译文件随工具箱打包。labels.json 用于设置、说明和分类，options.json 用于循环选项，screens.json 按方法限制固定文字的替换范围。英文命令、配置键、用户预设及内部页签选择保持原样。未匹配的方法保留英文。

测试会在三个独立的 BossMod 加载环境中检查标签读取、跟随状态文字、选项显示、配置字段、页签选择及卸载恢复。测试不绘制实际界面。卫月日志中的「BossMod 汉化」记录本次安装和跳过的界面方法数。

同一个界面方法存在多个已核对的版本时，可在 screens.json 的同一条记录中用 AlternateHashes 列出其他指纹。只有比较过代码、显示位置和文字用途后才应加入。用 7.5.8.24 和 7.5.8.25 分别跑一次界面测试，确认 AI 跟随状态正常翻译，每版均只安装 80 个界面方法。

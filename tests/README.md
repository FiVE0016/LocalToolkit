# 插件更新后的离线检查

在仓库根目录使用 PowerShell。先把变量换成本机正在使用的目录。测试只读取已安装的插件，界面测试在单独的进程中加载 DLL，不向游戏发送输入。

```powershell
$launcher = Join-Path $env:APPDATA 'XIVLauncherCN'
$hooks = Join-Path $launcher 'addon\Hooks\26-12-12-01'
$plugins = Join-Path $launcher 'installedPlugins'
$boss = Join-Path $plugins 'BossMod\7.5.8.25'
$wrath = Join-Path $plugins 'WrathCombo\1.0.4.29'
$duty = Join-Path $plugins 'AutoDuty\0.0.0.403'
$env:DALAMUD_HOME = $hooks
dotnet build .\LocalToolkit.csproj -c Release
dotnet run --project .\tests\Compatibility -c Release -- $hooks "$boss\BossMod.dll" "$wrath\WrathCombo.dll" "$duty\AutoDuty.dll"
dotnet run --project .\tests\BossModChinese -c Release -- $hooks $boss .\bin\Release\win-x64\LocalToolkit.dll
```

## 战斗协作

先确认插件实例仍由卫月加载。AutoDuty 的运行状态优先从公开接口获取，暂停、循环间隙、独立寻路助手按实际字段和枚举名补充判断。vnavmesh 移动前检查当前提供者、通道与路线，工具箱只停止能够确认归属的路线。QST 和 Lifestream 借用目标时同时核对活动状态和调用方。

对需要读写插件内部的功能，已测版本保留原验证路径。新版本分功能比较需要的方法及其参数、局部变量、分支、异常处理、常量、被引用成员。比较会忽略程序集编译标识和元数据行号。只读接口和公开配置还会单独检查字段、类型和枚举。报告中的 NEW 表示方法有差异，ERROR 表示无法完成检查。不要直接把输出复制进 VerifiedPluginMethods.cs，先复核变化影响和联动测试。方法指纹无法覆盖间接调用的所有行为。

## BossMod 中文界面

在工具箱的「维护 → BossMod 中文界面」控制。翻译文件随工具箱打包。labels.json 用于设置、说明和分类，options.json 用于循环选项，screens.json 按方法限制固定文字的替换范围。英文命令、配置键、用户预设及内部页签选择保持原样。未匹配的方法保留英文。

测试会在三个独立的 BossMod 加载环境中检查标签读取、跟随状态文字、选项显示、配置字段、页签选择及卸载恢复。测试不绘制实际界面。卫月日志中的「BossMod 汉化」记录本次安装和跳过的界面方法数。

同一个界面方法存在多个已核对的版本时，可在 screens.json 的同一条记录中用 AlternateHashes 列出其他指纹。只有比较过代码、显示位置和文字用途后才应加入。用 7.5.8.24 和 7.5.8.25 分别跑一次界面测试，确认 AI 跟随状态正常翻译，每版均只安装 80 个界面方法。

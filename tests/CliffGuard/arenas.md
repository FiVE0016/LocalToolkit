# 悬崖防护的场地依据

[`CliffArena.For`](../../CliffArenas.cs) 按国服 `TerritoryType` 匹配下表中的 46 个区域。表中坐标以游戏世界的 X、Z 为准，尺寸为游戏内距离单位。圆形列半径，方形列半边长，矩形列 X 轴半宽 × Z 轴半长。例如 850 的 X 范围是 85 至 115，Z 范围是 80 至 120。

## 核对记录

国服游戏数据表 `ContentFinderCondition` 提供副本名、区域和下表的 CFC 行号。场地形状来自国服碰撞场景和 BossMod 7.5.8.25 的 `BossMod.Modules.dll`。共用场景而没有独立模块的难度在表中注明。最右列链接记录各场战斗的坠落机制。三项依据分别用于辨认副本、核对几何和判断外沿坠落风险。普通雷达边框本身不足以证明玩家离开后会死亡。

| 区域 | CFC | 副本 | BossMod 模块 | 外沿 | 中心 X, Z | 坠落机制参考 |
|---:|---:|---|---|---|---|---|
| 293 | 60 | 泰坦歼灭战 | `T13TitanH` | 圆形 25 | 0, 0 | [The Navel Hard](https://ffxiv.consolegameswiki.com/wiki/The_Navel_%28Hard%29) |
| 296 | 64 | 泰坦歼殛战 | `Ex3Titan` | 圆形 25 | 0, 0 | [The Navel Extreme](https://eorzeantavern.com/the-navel-extreme/) |
| 517 | 134 | 萨菲洛特歼灭战 | 国服 a2fd 碰撞网格，参照 `Un2Sephirot` | 圆形 20 | 0, 0 | [Containment Bay S1T7](https://ffxiv.consolegameswiki.com/wiki/Containment_Bay_S1T7) |
| 524 | 135 | 萨菲洛特歼殛战 | 与普通版共用 a2fd | 圆形 20 | 0, 0 | [Containment Bay S1T7 Extreme](https://ffxiv.consolegameswiki.com/wiki/Containment_Bay_S1T7_%28Extreme%29) |
| 556 | 168 | 禁忌城邦玛哈 | `A24Ozma` | 圆环 18.5 至 25.5 与三座平台 | 280, -410 | [The Weeping City of Mhach](https://ffxiv.consolegameswiki.com/wiki/The_Weeping_City_of_Mhach#Ozma) |
| 679 | 239 | 神龙歼灭战 | `T03Shinryu` | 下层方形 20，上层方形 30 | 0, 0 | [The Royal Menagerie](https://ffxiv.consolegameswiki.com/wiki/The_Royal_Menagerie) |
| 719 | 263 | 吉祥天女歼灭战 | `T02Lakshmi` | 圆形 20 | 0, 0 | [Emanation](https://ffxiv.consolegameswiki.com/wiki/Emanation) |
| 720 | 264 | 吉祥天女歼殛战 | 与普通版共用 g3fa，地板与坠落区 6925077 一致 | 圆形 20 | 0, 0 | [Emanation Extreme](https://ffxiv.consolegameswiki.com/wiki/Emanation_%28Extreme%29) |
| 730 | 278 | 神龙梦幻歼灭战 | `Ex3Shinryu` | 下层方形 30，上层方形 20 和 30 | 0, 0 和 0, -80 | [Shinryu’s Domain](https://ffxiv.consolegameswiki.com/wiki/The_Minstrel%27s_Ballad%3A_Shinryu%27s_Domain) |
| 751 | 289 | 欧米茄时空狭缝 西格玛幻境4 | `Kefka` | 圆形 20 | 0, 0 | [Sigmascape V4.0](https://ffxiv.consolegameswiki.com/wiki/Sigmascape_V4.0) |
| 798 | 587 | 欧米茄时空狭缝 阿尔法幻境1 | `Chaos` | 方形 20 | 100, 100 | [Alphascape V1.0](https://ffxiv.consolegameswiki.com/wiki/Alphascape_V1.0) |
| 801 | 590 | 欧米茄时空狭缝 阿尔法幻境4 | `OmegaM` | 圆形 20 | 100, 100 | [Alphascape V4.0](https://ffxiv.consolegameswiki.com/wiki/Alphascape_V4.0) |
| 845 | 657 | 缇坦妮雅歼灭战 | `T01Titania` | 方形 20 | 100, 100 | [The Dancing Plague](https://finalfantasy.fandom.com/wiki/The_Dancing_Plague) |
| 858 | 658 | 缇坦妮雅歼殛战 | 与普通版共用 n4fa，见下文 | 方形 20 | 100, 100 | [The Dancing Plague Extreme](https://ffxiv.consolegameswiki.com/wiki/The_Dancing_Plague_(Extreme)) |
| 850 | 684 | 伊甸希望乐园 觉醒之章2 | `E02Voidwalker` | 矩形 15 × 20 | 100, 100 | [Descent](https://ffxiv.consolegameswiki.com/wiki/Eden%27s_Gate%3A_Descent) |
| 851 | 682 | 伊甸希望乐园 觉醒之章3 | `E03Leviathan` | 方形 20 | 100, 100 | [Inundation](https://ffxiv.consolegameswiki.com/wiki/Eden%27s_Gate%3A_Inundation) |
| 852 | 689 | 伊甸希望乐园 觉醒之章4 | `E04Titan` | 方形 20 | 100, 100 | [Sepulture](https://ffxiv.consolegameswiki.com/wiki/Eden%27s_Gate%3A_Sepulture) |
| 902 | 715 | 伊甸希望乐园 共鸣之章1 | `E05Ramuh` | 矩形 20 × 15 | 100, 100 | [Fulmination](https://ffxiv.consolegameswiki.com/wiki/Eden%27s_Verse%3A_Fulmination) |
| 904 | 726 | 伊甸希望乐园 共鸣之章3 | `E07TheIdolOfDarkness` | 方形 20 | 100, 100 | [Iconoclasm](https://ffxiv.consolegameswiki.com/wiki/Eden%27s_Verse%3A_Iconoclasm) |
| 905 | 728 | 伊甸希望乐园 共鸣之章4 | `E08Shiva` | 圆形 20 | 100, 100 | [Refulgence](https://ffxiv.consolegameswiki.com/wiki/Eden%27s_Verse%3A_Refulgence) |
| 992 | 802 | 佐迪亚克歼灭战 | `T01Zodiark` | 方形 20 | 100, 100 | [The Dark Inside](https://ffxiv.consolegameswiki.com/wiki/The_Dark_Inside) |
| 993 | 803 | 佐迪亚克暝暗歼灭战 | `Ex1Zodiark` | 方形 20 | 100, 100 | [Zodiark’s Fall](https://ffxiv.consolegameswiki.com/wiki/The_Minstrel%27s_Ballad%3A_Zodiark%27s_Fall) |
| 997 | 796 | 终结之战 | `T03Endsinger` | 圆形 20 | 100, 100 | [The Final Day](https://ffxiv.consolegameswiki.com/wiki/The_Final_Day) |
| 998 | 846 | 终极之战 | `Ex3Endsinger` | 圆形 20 | 100, 100 | [Endsinger's Aria](https://eorzeantavern.com/minstrels-ballad-endsingers-aria/) |
| 1046 | 57 | 泰坦讨伐战 | `T02TitanN` | 圆形 20 | 0, 0 | [The Navel](https://ffxiv.consolegameswiki.com/wiki/The_Navel) |
| 1095 | 886 | 卢比坎特歼灭战 | `T05Rubicante` | 圆形 20 | 100, 100 | [Mount Ordeals](https://ffxiv.consolegameswiki.com/wiki/Mount_Ordeals) |
| 1096 | 924 | 卢比坎特歼殛战 | `Ex5Rubicante` | 圆形 20 | 100, 100 | [Mount Ordeals Extreme](https://ffxiv.consolegameswiki.com/wiki/Mount_Ordeals_%28Extreme%29) |
| 1140 | 949 | 高贝扎歼灭战 | `T06Golbez` | 方形 15 | 100, 100 | [The Voidcast Dais](https://ffxiv.consolegameswiki.com/wiki/The_Voidcast_Dais) |
| 1141 | 950 | 高贝扎歼殛战 | `Ex6Golbez` | 方形 15 | 100, 100 | [The Voidcast Dais Extreme](https://www.icy-veins.com/ffxiv/the-voidcast-dais-extreme-trial-guide) |
| 1149 | 938 | 万魔殿 荒天之狱2 | `P10NPandaemonium` | 矩形 29 × 22.5 | 100, 92.5 | [The Tenth Circle](https://ffxiv.consolegameswiki.com/wiki/Anabaseios%3A_The_Tenth_Circle) |
| 1150 | 939 | 零式万魔殿 荒天之狱2 | `P10SPandaemonium` | 矩形 30 × 22.5 | 100, 92.5 | [The Tenth Circle Savage](https://ffxiv.consolegameswiki.com/wiki/Anabaseios%3A_The_Tenth_Circle_%28Savage%29) |
| 1154 | 943 | 零式万魔殿 荒天之狱4 | `P12S1Athena` | 方形 20 | 100, 100 | [The Twelfth Circle Savage](https://ffxiv.consolegameswiki.com/wiki/Anabaseios%3A_The_Twelfth_Circle_%28Savage%29) |
| 1168 | 964 | 泽罗姆斯歼灭战 | `T07Zeromus` | 方形 20 | 100, 100 | [The Abyssal Fracture](https://ffxiv.consolegameswiki.com/wiki/The_Abyssal_Fracture) |
| 1169 | 965 | 泽罗姆斯歼殛战 | `Ex7Zeromus` | 方形 20 | 100, 100 | [The Abyssal Fracture Extreme](https://ffxiv.consolegameswiki.com/wiki/The_Abyssal_Fracture_%28Extreme%29) |
| 1195 | 832 | 艳翼蛇鸟歼灭战 | `T01Valigarmanda` | 矩形 20 × 15 | 100, 100 | [Worqor Lar Dor](https://www.icy-veins.com/ffxiv/worqor-lar-dor-trial-guide) |
| 1196 | 833 | 艳翼蛇鸟歼殛战 | `Ex1Valigarmanda` | 矩形 20 × 15 | 100, 100 | [Worqor Lar Dor Extreme](https://www.icy-veins.com/ffxiv/worqor-lar-dor-extreme-trial-guide) |
| 1202 | 984 | 永恒女王歼灭战 | `T03QueenEternal` | 方形 20 | 100, 100 | [The Interphos](https://ffxiv.consolegameswiki.com/wiki/The_Interphos) |
| 1225 | 985 | 阿卡狄亚登天斗技场 轻量级1 | `RM01NBlackCat` | 方形 20 | 100, 100 | [AAC Light-heavyweight M1](https://ffxiv.consolegameswiki.com/wiki/AAC_Light-heavyweight_M1) |
| 1226 | 986 | 阿卡狄亚零式登天斗技场 轻量级1 | `RM01SBlackCat` | 方形 20 | 100, 100 | [AAC Light-heavyweight M1 Savage](https://ffxiv.consolegameswiki.com/wiki/AAC_Light-heavyweight_M1_%28Savage%29) |
| 1231 | 991 | 阿卡狄亚登天斗技场 轻量级4 | `RM04NWickedThunder` | 方形 20 | 100, 100 | [AAC Light-heavyweight M4](https://ffxiv.consolegameswiki.com/wiki/AAC_Light-heavyweight_M4) |
| 1320 | 1068 | 阿卡狄亚登天斗技场 重量级1 | `RM09VampFatale` | 方形 20 | 100, 100 | [AAC Heavyweight M1](https://ffxiv.consolegameswiki.com/wiki/AAC_Heavyweight_M1) |
| 1321 | 1069 | 阿卡狄亚零式登天斗技场 重量级1 | `RM09SVampFatale` | 方形 20 | 100, 100 | [AAC Heavyweight M1 Savage](https://ffxiv.consolegameswiki.com/wiki/AAC_Heavyweight_M1_%28Savage%29) |
| 1324 | 1072 | 阿卡狄亚登天斗技场 重量级3 | `RM11TheTyrant` | 矩形 26 × 20 | 100, 100 | [AAC Heavyweight M3](https://ffxiv.consolegameswiki.com/wiki/AAC_Heavyweight_M3) |
| 1325 | 1073 | 阿卡狄亚零式登天斗技场 重量级3 | `RM11STheTyrant` | 矩形 26 × 20 | 100, 100 | [AAC Heavyweight M3 Savage](https://ffxiv.consolegameswiki.com/wiki/AAC_Heavyweight_M3_%28Savage%29) |
| 1326 | 1074 | 阿卡狄亚登天斗技场 重量级4 | `RM12NTheLindwurm` | 矩形 20 × 15 | 100, 100 | [AAC Heavyweight M4](https://ffxiv.consolegameswiki.com/wiki/AAC_Heavyweight_M4) |
| 1372 | 1118 | 神龙幻巧战 | `Un2Shinryu` | 下层方形 30，上层方形 20 和 30 | 0, 0 和 0, -80 | 与 730 使用相同的 g3fc 平台层和碎格事件物件，见下文 |

## 通用地面探测

固定边界与实时探测可以独立工作。`CliffGround.Eligible` 核对反查的区域号，限定国服 `ContentType` 4、5、28、37、39，要求在 PvE 副本内。跨高度的神龙和玛哈采用专用逻辑。地面探测不能判断副本机制或场外地板是否致死。未列入上表的区域不推测场地中心和尺寸。

探测调用当前游戏的角色碰撞层，沿 Y 轴从角色高度上方 1.5 米检查到下方 6 米。脚下高度误差超过 0.25 米、过场、碰撞场景加载中或探测结果不可靠时不按空地拦截。步行要求前方、再向前 0.12 米和至少一侧空缺。位移要求预计落点及左右各 0.08 米均悬空，允许跨过缺口落在有支撑的另一侧。不会取消已有的外沿和特殊地板判定。

## 缇坦妮雅两种难度

普通版与极版使用同一个国服场景 `n4fa`。在 `level/planmap.lgb` 中，`LVD_zone` 外围区域 7941151 至 7941154 的内沿为 X 和 Z 各 80 至 120。场地组件 7933992 和普通版模块均给出中心 (100, 100)、半边长 20。极版没有独立的 BossMod 模块，按实地图层核对。首领消失和小怪阶段仍检查外框。

## 禁忌城邦玛哈的奥兹玛

[`OzmaFloor`](../../OzmaFloor.cs) 使用 `A24Ozma.MakeBounds` 的圆环和三块矩形的并集。第一块从中心向 Z 正方向延伸，沿轴线的范围为 11.355 至 36.555，半宽 5.5。另两块绕中心各转 120° 和 -120°。地面移动检查整段短距离轨迹，允许在圆环和平台相接处通行。位移技能只检查预计落点。

国服场景 `z2r2` 的 `a4_ozma` 层以 Y = -445 为基准，`LVD_boss_3_gimmick` 的三座平台组件位于 Y = -444.7。结合回放，保护范围限定在台面高度 -444.9 上下 0.6 以内，且中心附近必须有存活的奥兹玛（5472）。开战前上台就保护，黑洞传送、离台、击败首领后及副本其他地点不拦截。

## 神龙分层与地板

[`ShinryuFloor`](../../ShinryuFloor.cs) 使用国服场景 g3fb、g3fc 的台面高度。下层 Y 为 -380，上层为 620，容差 2。730 和 1372 的上层小台中心为 (0, -80)，上下层大台中心均为 (0, 0)。[爬尾换台](https://ffxiv.consolegameswiki.com/wiki/The_Minstrel%27s_Ballad%3A_Shinryu%27s_Domain)和[跳到龙背](https://clees.me/guides/shinryu-ex/)时会离开台面高度，恢复到台面后才继续检查。

730 和 1372 共用 g3fc 场景，两版的平台物件编号、高度、位置和碎格状态一致。下层每 50 毫秒读取事件物件 2007457 的当前状态。卫月提供的物件原点和格子中心相差可达数米。按国服 g3fc 场景的布局编号确定九格，自北向南每行从西到东为 7068709、7068710、7068711，7068712、7068717、7068713，7068714、7068715、7068716。排除同种物件中的中央特效 7068760。九宫格的 X、Z 中心分别取 -20、0、20，每格半宽 10。物件原点只用于核对高度和所在格。状态 2 表示破损，状态 4 的裂纹格仍可通行。忽略不同高度、位置不符和重复格。强制换台时九格同时消失，无法用单格状态判断危险方向，此时不做碎格拦截。离战后重新识别。步行检查线段是否进入缺口，技能只检查落点。

## 适用边界

- 除上面列出的动态判定外，固定数据只覆盖主场地外框。探地能补充识别实际失去碰撞支撑的部分破洞、缺板和缩圈。机制强制的击退或滑行无法纠正。
- 泰坦三场（293、296、1046）使用开场半径，地面收缩后会漏判。
- [罗波那歼灭战](https://ffxiv.consolegameswiki.com/wiki/Thok_ast_Thok_%28Hard%29)（432）和[德尔塔幻境4](https://ffxiv.gamerescape.com/wiki/Deltascape_V4.0)（694）的围墙会在战斗中破损。当前没有逐段跟踪围墙状态，为避免误拦，这两个区域不设固定边界。
- 851 的平台会分裂。905 采用 `Phase1Center` 和 `Phase1Bounds`，两处远离主场地的小平台不在保护范围内。
- 1149、1150 包含左右侧台。普通版 `Platforms` 的侧台横向偏移为 25，半宽为 4，合计 29。零式版按模块矩形取 30。场内的毒池和侧台之间的空隙没有保护。1154 使用第一阶段外框，`P12S2PallasAthena` 的默认矩形中心为 (100, 95)，半宽 20、半长 15，位于第一阶段外框内。
- 1202、1320、1321 会更换场地形状，1225、1226、1326 会出现地板破洞，1231 会缩成狭长区域。1324、1325 按分场时两侧平台的最大外沿计算，因此初始方形场地的东西两边不受保护。
- 未登记的区域只在符合通用探测条件时检查地面。即使形状相同，其他副本也可能存在实体围栏、可通行出口或安全落点。新增区域时应逐个核对普通和高难版本，并检查转阶段后安全平台是否会超出原有外框。
- 表中数据来自离线资料核对，未逐场实测，无法保证每个阶段、每种移动方式都能及时停下。

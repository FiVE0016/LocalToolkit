namespace LocalToolkit;

// Size 是圆半径或 X 轴半宽，未指定 HalfZ 的矩形为正方形。依据见 tests/CliffGuard/arenas.md。
internal readonly record struct CliffArena(float X, float Z, float Size, bool Circle, float? HalfZ = null)
{
    internal float SizeZ => HalfZ ?? Size;
    internal ushort BrokenTiles { get; init; }
    internal bool IsOzma { get; init; }

    internal static CliffArena? For(uint territory) => territory switch
    {
        293 or 296 => new(0, 0, 25, true),            // 泰坦歼灭战、歼殛战
        517 or 524 => new(0, 0, 20, true),            // 萨菲洛特
        OzmaFloor.Territory => OzmaFloor.Arena,       // 禁忌城邦玛哈，仅奥兹玛主场地
        679 => new(0, 0, 20, false),                  // 神龙歼灭战，按高度切换台面
        719 or 720 => new(0, 0, 20, true),            // 吉祥天女
        730 or 1372 => new(0, 0, 30, false),          // 神龙梦幻和幻巧战，另检查下层碎格
        751 => new(0, 0, 20, true),                   // 欧米茄时空狭缝 西格玛幻境4
        798 => new(100, 100, 20, false),              // 欧米茄时空狭缝 阿尔法幻境1
        801 => new(100, 100, 20, true),               // 欧米茄时空狭缝 阿尔法幻境4
        845 or 858 => new(100, 100, 20, false),       // 缇坦妮雅，两版共用 n4fa
        850 => new(100, 100, 15, false, 20),          // 伊甸希望乐园 觉醒之章2
        851 or 852 => new(100, 100, 20, false),       // 伊甸希望乐园 觉醒之章 3、4
        902 => new(100, 100, 20, false, 15),          // 伊甸希望乐园 共鸣之章1
        904 => new(100, 100, 20, false),              // 伊甸希望乐园 共鸣之章3
        905 => new(100, 100, 20, true),               // 伊甸希望乐园 共鸣之章4
        992 or 993 => new(100, 100, 20, false),       // 佐迪亚克
        997 or 998 => new(100, 100, 20, true),        // 终结之战、终极之战
        1046 => new(0, 0, 20, true),                  // 泰坦讨伐战
        1095 or 1096 => new(100, 100, 20, true),      // 卢比坎特
        1140 or 1141 => new(100, 100, 15, false),     // 高贝扎
        1149 => new(100, 92.5f, 29, false, 22.5f),   // 万魔殿 荒天之狱2
        1150 => new(100, 92.5f, 30, false, 22.5f),   // 零式万魔殿 荒天之狱2
        1154 => new(100, 100, 20, false),             // 零式万魔殿 荒天之狱4
        1168 or 1169 => new(100, 100, 20, false),     // 泽罗姆斯
        1195 or 1196 => new(100, 100, 20, false, 15), // 艳翼蛇鸟
        1202 => new(100, 100, 20, false),             // 永恒女王
        1225 or 1226 => new(100, 100, 20, false),     // 阿卡狄亚 轻量级 1
        1231 => new(100, 100, 20, false),             // 阿卡狄亚 轻量级 4
        1320 or 1321 => new(100, 100, 20, false),     // 阿卡狄亚 重量级 1
        1324 or 1325 => new(100, 100, 26, false, 20), // 阿卡狄亚 重量级 3
        1326 => new(100, 100, 20, false, 15),         // 阿卡狄亚 重量级 4
        _ => null,
    };
}

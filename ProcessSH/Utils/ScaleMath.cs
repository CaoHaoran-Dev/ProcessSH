namespace ProcessSH.Utils;

/// <summary>
/// 逻辑单位 → 物理像素的纯换算。
/// 抽成不依赖窗口的静态类，便于单元测试；<see cref="DisplayScale"/> 负责拿到 DPI 后转调这里。
/// </summary>
public static class ScaleMath
{
    public static int ToPixels(double logical, double factor)
    {
        if (double.IsNaN(logical) || logical <= 0) return 0;
        if (!(factor > 0)) factor = 1.0;

        return (int)Math.Round(logical * factor);
    }
}

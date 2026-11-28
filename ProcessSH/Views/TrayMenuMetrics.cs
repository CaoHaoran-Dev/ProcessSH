namespace ProcessSH.Views;

/// <summary>
/// 托盘菜单的尺寸计算。刻意抽成纯函数：
/// 尺寸只由"条目数 / 分隔线数 / 内容宽度"决定，不依赖布局时机，
/// 因此可以脱离 UI 直接单元测试（也就是当初"显示不满"那类问题的回归测试）。
/// </summary>
public static class TrayMenuMetrics
{
    /// <summary>单行高度（逻辑单位）。行高固定，窗口高度才能精确等于内容高度。</summary>
    public const double RowHeight = 32;

    /// <summary>分隔线占位高度：1px 线 + 上下各 4 的间距。</summary>
    public const double SeparatorHeight = 9;

    /// <summary>与菜单 StackPanel 的 Spacing 保持一致，必须计入高度，否则底部会多出一条空白。</summary>
    public const double ItemSpacing = 1;

    /// <summary>卡片 Border 的 Padding(4×2) + BorderThickness(1×2)。</summary>
    public const double CardExtra = 10;

    public const double MinWidth = 160;
    public const double MaxWidth = 350;

    /// <summary>量不到内容宽度时使用的经验值。</summary>
    public const double FallbackWidth = 220;

    /// <summary>窗口高度 = 行数×行高 + 分隔线 + 间距 + 卡片内边距。</summary>
    public static double Height(int itemCount, int separatorCount)
    {
        if (itemCount < 0) itemCount = 0;
        if (separatorCount < 0) separatorCount = 0;

        var children = itemCount + separatorCount;
        var spacing = Math.Max(0, children - 1) * ItemSpacing;

        return itemCount * RowHeight
             + separatorCount * SeparatorHeight
             + spacing
             + CardExtra;
    }

    /// <summary>窗口宽度 = 内容自然宽度 + 卡片内边距，并夹在最小/最大之间。</summary>
    public static double Width(double contentWidth)
    {
        var width = double.IsNaN(contentWidth) || contentWidth <= 1
            ? FallbackWidth
            : contentWidth + CardExtra;

        return Math.Clamp(width, MinWidth, MaxWidth);
    }

    /// <summary>菜单左上角坐标（与入参同一单位，实际使用中是物理像素）。</summary>
    public readonly record struct MenuPlacement(int X, int Y);

    /// <summary>
    /// 决定菜单弹出的位置。
    /// <para>
    /// 关键点：工作区（<paramref name="workY"/> + <paramref name="workHeight"/>）是**不含任务栏**的，
    /// 而托盘图标长在任务栏上，鼠标点它时 <paramref name="cursorY"/> 落在工作区下方。
    /// 所以"在托盘上面"= 菜单底边贴住工作区底边，而不是跟着光标走。
    /// </para>
    /// </summary>
    public static MenuPlacement Place(
        int cursorX, int cursorY,
        int width, int height,
        int workX, int workY, int workWidth, int workHeight,
        int gap)
    {
        var workRight = workX + workWidth;
        var workBottom = workY + workHeight;

        int x = cursorX;
        int y;

        if (cursorY >= workBottom)
        {
            // 点在任务栏上（托盘菜单的常态）：贴着任务栏上沿向上弹出
            y = workBottom - height - gap;
        }
        else if (cursorY + height + gap <= workBottom)
        {
            // 光标下方放得下：向下展开
            y = cursorY + gap;
        }
        else
        {
            // 否则向上翻
            y = cursorY - height - gap;
        }

        // 夹回工作区：先按右下限收紧、再按左上限抬高，
        // 这样即使菜单比工作区还高，也会贴住顶部而不是跑到屏幕外。
        x = Math.Max(workX, Math.Min(x, workRight - width));
        y = Math.Max(workY, Math.Min(y, workBottom - height));

        return new MenuPlacement(x, y);
    }
}

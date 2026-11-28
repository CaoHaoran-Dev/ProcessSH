using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using ProcessSH.Models;
using ProcessSH.Utils;
using Windows.Graphics;
using Windows.System;

namespace ProcessSH.Views;

/// <summary>托盘菜单里的一项。Invoke 为 null（同时 Label 为空）表示分隔线。</summary>
public sealed class TrayMenuItem
{
    public string Glyph { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Shortcut { get; init; } = string.Empty;
    public Action? Invoke { get; init; }

    public bool IsSeparator => Invoke == null && string.IsNullOrEmpty(Label);

    public static TrayMenuItem Separator() => new();
}

/// <summary>
/// 托盘右键菜单：一个无边框的 WinUI 窗口，内容就是 Border + 竖排按钮。
/// <para>
/// 两点刻意为之：
/// 1. 不用 <c>MenuFlyout</c>。WinUI 的 MenuFlyout 会自行套一层 ScrollViewer，
///    落到托盘场景就成了"可滚动列表"。这里只有 StackPanel，永不滚动。
/// 2. 尺寸按固定行高算术算出来（不依赖布局测量）。行高写死，条目数已知，
///    所以窗口和内容永远严丝合缝——不会裁切，也不会留白。
/// </para>
/// </summary>
public sealed partial class TrayMenuWindow : Window
{
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_NCRENDERING_POLICY = 2;
    private const int DWMWCP_ROUND = 2;
    private const int DWMNCRP_ENABLED = 1;

    /// <summary>菜单在光标上方时留出的缝隙。</summary>
    private const int Gap = 2;

    private readonly List<Button> _buttons = new();
    private int _focusedIndex = -1;
    private int _itemCount;
    private int _separatorCount;
    private bool _animated;

    public TrayMenuWindow(IReadOnlyList<TrayMenuItem> items)
    {
        InitializeComponent();

        var appWindow = DisplayScale.AppWindowFor(this);
        if (appWindow != null)
        {
            if (appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
                presenter.SetBorderAndTitleBar(false, false);
            }

            appWindow.IsShownInSwitchers = false;
        }

        // 弹出层用亚克力：系统 Flyout / 右键菜单就是这个观感。
        // 不跟随主窗口的材质设置 —— Mica 是窗口级效果，用在浮层上会显得很"平"；
        // 系统不支持亚克力时 BackdropHelper 会自动降级为纯色。
        BackdropHelper.Apply(this, WindowMaterial.Acrylic);

        TryRoundCorners();

        // 允许用合成层的 "Translation" 属性做位移动画（XAML 的 Translation 需要先开启）
        try { ElementCompositionPreview.SetIsTranslationEnabled(MenuCard, true); } catch { }

        BuildItems(items);

        ItemsPanel.KeyDown += OnMenuKeyDown;

        // 点到别处就收起（与系统菜单一致）
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
                Close();
        };
    }

    private void TryRoundCorners()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;

            var preference = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));

            // 去掉边框后 DWM 会连投影一起关掉，这里把非客户区渲染要回来，让菜单有和其它程序一致的投影
            var renderingPolicy = DWMNCRP_ENABLED;
            DwmSetWindowAttribute(hwnd, DWMWA_NCRENDERING_POLICY, ref renderingPolicy, sizeof(int));
        }
        catch { }
    }

    private void BuildItems(IReadOnlyList<TrayMenuItem> items)
    {
        var hoverBrush = TryGetBrush("SubtleFillColorSecondaryBrush");
        var iconBrush = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        var shortcutBrush = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"];
        var dividerBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"];

        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                _separatorCount++;

                ItemsPanel.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(6, 4, 6, 4),
                    Background = dividerBrush,
                });
                continue;
            }

            _itemCount++;

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (!string.IsNullOrEmpty(item.Glyph))
            {
                var icon = new FontIcon
                {
                    Glyph = item.Glyph,
                    FontFamily = new FontFamily("Segoe Fluent Icons"),
                    FontSize = 14,
                    Width = 18,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = iconBrush,
                };
                Grid.SetColumn(icon, 0);
                row.Children.Add(icon);
            }

            var label = new TextBlock
            {
                Text = item.Label,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);

            if (!string.IsNullOrEmpty(item.Shortcut))
            {
                var shortcut = new TextBlock
                {
                    Text = item.Shortcut,
                    FontSize = 12,
                    Margin = new Thickness(28, 0, 2, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = shortcutBrush,
                };
                Grid.SetColumn(shortcut, 2);
                row.Children.Add(shortcut);
            }

            // 行高写死：窗口高度才能精确等于内容高度
            var button = new Button
            {
                Content = row,
                Height = TrayMenuMetrics.RowHeight,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 0, 8, 0),
            };

            if (hoverBrush != null)
            {
                button.Resources["ButtonBackgroundPointerOver"] = hoverBrush;
                button.Resources["ButtonBackgroundPressed"] = hoverBrush;
            }

            var captured = item;
            button.Click += (_, _) => ActivateItem(captured);

            _buttons.Add(button);
            ItemsPanel.Children.Add(button);
        }
    }

    private static Brush? TryGetBrush(string key)
    {
        try
        {
            return Application.Current.Resources[key] as Brush;
        }
        catch
        {
            return null;
        }
    }

    private void ActivateItem(TrayMenuItem item)
    {
        var action = item.Invoke;
        Close();
        action?.Invoke();
    }

    /// <summary>把菜单摆到鼠标位置：右下角放不下就翻到光标上方，并夹在工作区内。</summary>
    public void ShowAtCursor()
    {
        GetCursorPos(out var cursor);

        var appWindow = DisplayScale.AppWindowFor(this);
        if (appWindow == null) return;

        var scale = DisplayScale.FactorAtPoint(cursor.X, cursor.Y);

        // 宽度取内容的自然宽度；高度完全由行数决定，两者都在 TrayMenuMetrics 里算好（可单测）
        ItemsPanel.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        double logicalWidth = TrayMenuMetrics.Width(ItemsPanel.DesiredSize.Width);
        double logicalHeight = TrayMenuMetrics.Height(_itemCount, _separatorCount);

        int width = Math.Max(1, (int)Math.Ceiling(logicalWidth * scale));
        int height = Math.Max(1, (int)Math.Ceiling(logicalHeight * scale));

        appWindow.Resize(new SizeInt32(width, height));

        var display = DisplayArea.GetFromPoint(
            new PointInt32(cursor.X, cursor.Y), DisplayAreaFallback.Nearest);
        var workArea = display.WorkArea;

        // 位置计算全在纯函数里（可单测）：工作区不含任务栏，托盘图标在任务栏上，
        // 因此"在托盘上面"= 底边贴住工作区底边。
        var placement = TrayMenuMetrics.Place(
            cursor.X, cursor.Y,
            width, height,
            workArea.X, workArea.Y, workArea.Width, workArea.Height,
            Gap);

        // 动画起点必须在 Activate 之前设好，否则第一帧会先完整显示一次再播动画
        PrepareShowState(width, height, scale);

        appWindow.Move(new PointInt32(placement.X, placement.Y));

        Activate();

        // 等这一帧完成布局，再播放大/位移/淡入
        DispatcherQueue.TryEnqueue(PlayShowAnimation);

        if (_buttons.Count > 0)
            DispatcherQueue.TryEnqueue(() => FocusButton(0));
    }

    /// <summary>
    /// 动画起始状态：轻微缩小、下移 6px、全透明。窗口第一次呈现时就是这个样子，
    /// 所以看不到"先整块出现"的跳变。
    /// </summary>
    private void PrepareShowState(int physicalWidth, int physicalHeight, double scale)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(MenuCard);

            var logicalWidth = physicalWidth / (scale > 0 ? scale : 1.0);
            var logicalHeight = physicalHeight / (scale > 0 ? scale : 1.0);

            // 以卡片中心为缩放锚点，向上弹出的手感更自然
            visual.CenterPoint = new System.Numerics.Vector3(
                (float)(logicalWidth / 2), (float)(logicalHeight / 2), 0f);

            visual.Scale = new System.Numerics.Vector3(0.97f, 0.97f, 1f);
            visual.Opacity = 0f;
            visual.Properties.InsertVector3("Translation", new System.Numerics.Vector3(0f, 6f, 0f));
        }
        catch { }
    }

    /// <summary>直接把合成层的透明度设为指定值（用于动画前隐藏内容）。</summary>
    private void TrySetVisualOpacity(float opacity)
    {
        try
        {
            ElementCompositionPreview.GetElementVisual(MenuCard).Opacity = opacity;
        }
        catch { }
    }

    /// <summary>
    /// 弹出动画：0.97 → 1 放大、下移 6px → 0、淡入，全部 150ms 内完成。
    /// 用 Composition（与系统 Flyout 同一套合成器），不会被 XAML 布局打断；
    /// 起始状态由 <see cref="PrepareShowState"/> 在窗口显示前设好，所以第一帧就是"小 + 透明"。
    /// </summary>
    private void PlayShowAnimation()
    {
        if (_animated) return;
        _animated = true;

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(MenuCard);
            var compositor = visual.Compositor;

            var easing = compositor.CreateCubicBezierEasingFunction(
                new System.Numerics.Vector2(0.1f, 0.9f),
                new System.Numerics.Vector2(0.2f, 1f));

            var duration = TimeSpan.FromMilliseconds(150);

            var scaleAnimation = compositor.CreateVector3KeyFrameAnimation();
            scaleAnimation.Duration = duration;
            scaleAnimation.InsertKeyFrame(0f, new System.Numerics.Vector3(0.97f, 0.97f, 1f));
            scaleAnimation.InsertKeyFrame(1f, System.Numerics.Vector3.One, easing);
            visual.StartAnimation("Scale", scaleAnimation);

            // 向上弹出的方向感：从下方 6px 滑到位
            var translationAnimation = compositor.CreateVector3KeyFrameAnimation();
            translationAnimation.Duration = duration;
            translationAnimation.InsertKeyFrame(0f, new System.Numerics.Vector3(0f, 6f, 0f));
            translationAnimation.InsertKeyFrame(1f, System.Numerics.Vector3.Zero, easing);
            visual.StartAnimation("Translation", translationAnimation);

            var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
            opacityAnimation.Duration = TimeSpan.FromMilliseconds(120);
            opacityAnimation.InsertKeyFrame(0f, 0f);
            opacityAnimation.InsertKeyFrame(1f, 1f, easing);
            visual.StartAnimation("Opacity", opacityAnimation);
        }
        catch
        {
            // 动画失败不能让菜单不可见
            TrySetVisualOpacity(1f);
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(MenuCard);
                visual.Scale = System.Numerics.Vector3.One;
                visual.Properties.InsertVector3("Translation", System.Numerics.Vector3.Zero);
            }
            catch { }
        }
    }

    private void FocusButton(int index)
    {
        if (index < 0 || index >= _buttons.Count) return;

        _focusedIndex = index;
        _buttons[index].Focus(FocusState.Programmatic);
    }

    private void OnMenuKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Down:
                FocusButton(_buttons.Count == 0 ? -1 : (_focusedIndex + 1) % _buttons.Count);
                e.Handled = true;
                break;

            case VirtualKey.Up:
                FocusButton(_buttons.Count == 0 ? -1 : (_focusedIndex - 1 + _buttons.Count) % _buttons.Count);
                e.Handled = true;
                break;

            case VirtualKey.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }
}

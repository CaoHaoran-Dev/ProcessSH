using System.Runtime.InteropServices;
using System.Windows.Input;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using ProcessSH.Models;
using ProcessSH.Services;
using ProcessSH.Utils;
using ProcessSH.Views;
using WinRT.Interop;
using Windows.Graphics;

namespace ProcessSH;

public sealed partial class MainWindow : Window
{
    private readonly AppWindow _appWindow;

    private bool _trayMenuOpen;
    private bool _suppressHide;
    private bool _firstActivated;
    private bool _trayIconCreated;
    private DateTime _lastShownAt = DateTime.MinValue;

    private SettingsWindow? _settingsWindow;
    private AboutWindow? _aboutWindow;
    private HelpWindow? _helpWindow;
    private Window? _historyWindow;
    private TrayMenuWindow? _trayMenuWindow;

    private const int WindowWidth = 520;
    private const int ClassicBaseHeight = 200;
    private const int ClassicMaxHeight = 500;
    private const int LiteBaseHeight = 56;
    private const int LiteMaxHeight = 320;
    private const int LineHeightLogical = 20;
    private const int HistoryWidthLogical = 520;
    private const int HistoryHeightLogical = 420;

    /// <summary>最近一次输出行数，显示器缩放变化时据此重算窗口高度。</summary>
    private int _lastOutputLines;

    /// <summary>最近一次用于排版计算的缩放系数，用于发现"窗口被拖到了另一块显示器"。</summary>
    private double _lastScale = 1.0;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter,
        int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_SHOW = 5;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    /// <summary>主窗口：持有托盘图标与设置/帮助/关于窗口，永远只隐藏不关闭。</summary>
    public bool IsPrimary { get; }

    /// <summary>Lite 界面模式：无标题栏、单行输入、有输出才长高。</summary>
    public bool IsLite { get; }

    public ICommand ToggleWindowCommand { get; }

    /// <summary>托盘右键：弹出自绘的 WinUI 菜单。</summary>
    public ICommand ShowTrayMenuCommand { get; }

    public MainWindow() : this(isPrimary: true) { }

    public MainWindow(bool isPrimary)
    {
        IsPrimary = isPrimary;
        IsLite = AppSettings.Current.MainUIMode == MainUIMode.Lite;

        // x:Bind 在 InitializeComponent 期间求值，命令必须先就位，否则托盘事件绑到 null。
        ToggleWindowCommand = new RelayCommand(ToggleWindow);
        ShowTrayMenuCommand = new RelayCommand(ShowTrayMenu);

        InitializeComponent();

        // 托盘图标是"应用级"资源：多窗口里只让主窗口持有。
        // H.NotifyIcon 只在 Loaded 时才创建真正的托盘图标，所以这里在 Loaded 之前
        // 把元素摘出可视树，这个窗口就永远不会出现第二个图标。
        // 刻意不调用 Dispose：元素从未创建过图标，碰库的释放路径没有收益、只有风险。
        if (!isPrimary)
        {
            try { RootGrid.Children.Remove(TrayIcon); } catch { }
        }

        BackdropHelper.ApplyFromSettings(this);

        _appWindow = GetAppWindow();

        if (IsLite)
            ApplyLiteChrome();
        else
            ApplyClassicChrome();

        DisplayScale.ResizeLogical(this, WindowWidth, IsLite ? LiteBaseHeight : ClassicBaseHeight);
        PositionWindowBottomLeft();
        _appWindow.IsShownInSwitchers = false;
        _lastScale = DisplayScale.Factor(this);
        TrySetIcon();

        RootFrame.Navigate(typeof(MainPage));

        Activated += OnWindowActivated;
        Activated += OnFirstActivated;
        Closed += OnWindowClosed;

        ApplyLocalization();
        Localization.LanguageChanged += ApplyLocalization;
        Closed += (_, _) => Localization.LanguageChanged -= ApplyLocalization;

        // 兜底：库在 Loaded 时会自动创建托盘图标；万一那次创建没成功
        // （例如窗口被特殊会话/权限上下文启动），这里等布局就绪后再显式补一次。
        if (isPrimary)
        {
            RootGrid.Loaded += (_, _) => DispatcherQueue.TryEnqueue(async () =>
            {
                await Task.Delay(200);
                EnsureTrayIcon();
            });
        }
    }

    private void ApplyClassicChrome()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }
    }

    /// <summary>Lite：去掉标题栏与边框，只留一条输入行。</summary>
    private void ApplyLiteChrome()
    {
        AppTitleBar.Visibility = Visibility.Collapsed;

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }
    }

    private AppWindow GetAppWindow()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    private void TrySetIcon()
    {
        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(icon))
                _appWindow.SetIcon(icon);
        }
        catch { }
    }

    private void ApplyLocalization()
    {
        // 菜单项是点击时才构造的（TrayMenuWindow），文案与快捷键在这里不需要缓存；
        // 只有提示气泡需要跟随。
        if (IsPrimary)
        {
            try { TrayIcon.ToolTipText = "ProcessSH"; } catch { }
        }
    }

    /// <summary>托盘菜单里展示的显隐快捷键，跟设置里的实际热键保持一致。</summary>
    private static string ToggleHotkeyText()
    {
        var hotkey = AppSettings.Current.ToggleHotkey;
        return string.IsNullOrWhiteSpace(hotkey) ? "Ctrl+Alt+R" : hotkey;
    }

    private void PositionWindowBottomLeft()
    {
        var displayArea = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
        if (displayArea == null) return;

        var workArea = displayArea.WorkArea;
        var size = _appWindow.Size;

        // 边距按缩放换算，保证不同 DPI 下视觉距离一致
        int margin = Math.Max(1, (int)Math.Round(20 * DisplayScale.Factor(this)));
        int x = workArea.X + margin;
        int y = workArea.Y + workArea.Height - size.Height - margin;

        _appWindow.Move(new PointInt32(x, y));
    }

    /// <summary>
    /// 按输出行数从底部向上撑高窗口（Classic 上限 500 逻辑像素，Lite 上限 320）。
    /// 尺寸全程以逻辑单位计算，再按当前显示器缩放换算成物理像素。
    /// </summary>
    public void ResizeForOutput(int lineCount)
    {
        _lastOutputLines = Math.Max(0, lineCount);
        ApplyOutputSize();
    }

    private void ApplyOutputSize()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var scale = DisplayScale.Factor(this);

        int baseLogical = IsLite ? LiteBaseHeight : ClassicBaseHeight;
        int maxLogical = IsLite ? LiteMaxHeight : ClassicMaxHeight;
        int extraLogical = Math.Max(0, _lastOutputLines - 1) * LineHeightLogical;
        int targetLogical = Math.Min(baseLogical + extraLogical, maxLogical);

        int width = Math.Max(1, (int)Math.Round(WindowWidth * scale));
        int height = Math.Max(1, (int)Math.Round(targetLogical * scale));

        var pos = _appWindow.Position;
        var size = _appWindow.Size;

        // AppWindow.Size/Position 本来就是物理像素，不能再乘缩放；
        // 保持底边不动，窗口向上长高。
        int newY = pos.Y + size.Height - height;

        var displayArea = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
        if (displayArea != null && newY < displayArea.WorkArea.Y)
            newY = displayArea.WorkArea.Y;

        SetWindowPos(hwnd, IntPtr.Zero,
            pos.X, newY,
            width, height,
            SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>
    /// 窗口被拖到另一块缩放比例不同的显示器后，按新比例重算尺寸并贴回左下角。
    /// WinAppSDK 1.6 的 AppWindowChangedEventArgs 没有 DidDisplayChange，
    /// 所以在每次激活时比对一次当前缩放系数（代价可忽略，且只在变化时才动手）。
    /// </summary>
    private void SyncDisplayScale()
    {
        var scale = DisplayScale.Factor(this);
        if (Math.Abs(scale - _lastScale) < 0.01) return;

        _lastScale = scale;
        PositionWindowBottomLeft();
        ApplyOutputSize();
    }

    /// <summary>会话模式下标题带上当前目录。</summary>
    public void ApplySessionTitle(string title)
    {
        Title = title;
        TitleText.Text = title;
    }

    /// <summary>
    /// 确保托盘图标已创建（幂等）。
    /// 两种情况需要它：
    /// 1. 启动即隐藏时窗口内容不加载，<c>Loaded</c> 不触发，托盘图标不会自动出现；
    /// 2. 库的自动创建因权限/时序原因失败时，补一次。
    /// <c>Shell_NotifyIcon</c> 失败会抛异常，这里必须吞掉——托盘没建起来不该拖垮整个应用。
    /// </summary>
    public void EnsureTrayIcon()
    {
        if (!IsPrimary || _trayIconCreated) return;

        try
        {
            if (!TrayIcon.IsCreated)
            {
                // 关闭 Efficiency Mode：本应用要响应全局热键，不希望被降优先级。
                TrayIcon.ForceCreate(false);
            }

            _trayIconCreated = TrayIcon.IsCreated;

            if (!_trayIconCreated)
                System.Diagnostics.Debug.WriteLine("[Tray] 托盘图标仍未创建（Shell_NotifyIcon 可能被拒绝）");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Tray] 创建托盘图标失败: {ex.GetType().Name}: {ex.Message}");
        }
    }

    public void SuppressHide(bool suppress) => _suppressHide = suppress;

    /// <summary>设置窗口关闭后调用：只同步设置，不重建视图模型（重建会杀掉会话 shell）。</summary>
    public void RefreshMainPage()
    {
        if (RootFrame.Content is MainPage page)
            page.Refresh();
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
        {
            App.SetActive(this);
            SyncDisplayScale();
            return;
        }

        // 失焦隐藏。设置可能随时改过，所以每次实时读取而不是缓存。
        if (!AppSettings.Current.HideOnDeactivate) return;
        if (_trayMenuOpen) return;
        if (_suppressHide) return;
        if ((DateTime.Now - _lastShownAt).TotalMilliseconds < 500) return;

        HandleDeactivated();
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_firstActivated) return;
        if (args.WindowActivationState == WindowActivationState.Deactivated) return;

        _firstActivated = true;

        DispatcherQueue.TryEnqueue(async () =>
        {
            await Task.Delay(60);
            if (RootFrame.Content is MainPage page)
                page.FocusInput();
        });
    }

    // 失焦隐藏：延迟 100ms 再判断，避免刚显示就被自己关掉
    private void HandleDeactivated()
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            await Task.Delay(100);

            if (_trayMenuOpen) return;
            if (_suppressHide) return;
            if ((DateTime.Now - _lastShownAt).TotalMilliseconds < 500) return;

            _appWindow.Hide();
        });
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (IsPrimary)
        {
            // 主窗口关掉等于退出应用，不符合"托盘常驻"的预期：只隐藏。
            args.Handled = true;
            try { _appWindow.Hide(); } catch { }
            return;
        }

        App.RemoveWindow(this);
    }

    public void ShowWindow()
    {
        var hwnd = WindowNative.GetWindowHandle(this);

        _lastShownAt = DateTime.Now;
        App.SetActive(this);

        ShowWindow(hwnd, SW_SHOW);
        SetForegroundWindow(hwnd);
        Activate();

        DispatcherQueue.TryEnqueue(async () =>
        {
            await Task.Delay(60);

            if (RootFrame.Content is MainPage page)
                page.FocusInput();
        });
    }

    public void HideWindow() => _appWindow.Hide();

    public void ToggleWindow()
    {
        if (_appWindow.IsVisible) HideWindow();
        else ShowWindow();
    }

    /// <summary>托盘左键 / 菜单项：作用于"当前活动窗口"，多窗口时更符合直觉。</summary>
    private void ToggleActiveWindow() => (App.ActiveWindow ?? this).ToggleWindow();

    /// <summary>托盘右键：显示自绘的 WinUI 菜单。</summary>
    private void ShowTrayMenu()
    {
        if (_trayMenuWindow != null)
        {
            _trayMenuWindow.Activate();
            return;
        }

        var items = new List<TrayMenuItem>
        {
            new()
            {
                Label = Localization.Get("tray.newwindow"),
                Shortcut = "Ctrl+N",
                Invoke = () => App.NewWindow(),
            },
            new()
            {
                Label = Localization.Get("tray.toggle"),
                Shortcut = ToggleHotkeyText(),
                Invoke = ToggleActiveWindow,
            },
            TrayMenuItem.Separator(),
            new()
            {
                Label = Localization.Get("tray.clearhistory"),
                Invoke = () => CommandHistory.Shared.ClearAll(),
            },
            new()
            {
                Label = Localization.Get("tray.settings"),
                Shortcut = "Ctrl+,",
                Invoke = OpenSettings,
            },
            new()
            {
                Label = Localization.Get("tray.help"),
                Shortcut = "F1",
                Invoke = OpenHelp,
            },
            new()
            {
                Label = Localization.Get("tray.about"),
                Invoke = OpenAbout,
            },
            TrayMenuItem.Separator(),
            new()
            {
                Label = Localization.Get("tray.quit"),
                Invoke = () => Environment.Exit(0),
            },
        };

        // 菜单打开期间不要把主窗口收起来（与系统菜单的手感一致）
        _trayMenuOpen = true;

        try
        {
            var menu = new TrayMenuWindow(items);
            _trayMenuWindow = menu;

            menu.Closed += (_, _) =>
            {
                _trayMenuOpen = false;
                _trayMenuWindow = null;
            };

            menu.ShowAtCursor();
        }
        catch (Exception ex)
        {
            // 菜单打不开也不能把"抑制隐藏"的标记留在原地，否则窗口再也收不起来
            System.Diagnostics.Debug.WriteLine($"[Tray] 菜单打开失败: {ex}");
            _trayMenuOpen = false;
            _trayMenuWindow = null;
        }
    }

    /// <summary>打开设置窗口（已展开则置前）。主窗口与 Ctrl+, 共用。</summary>
    public void OpenSettings()
    {
        if (_settingsWindow != null) { _settingsWindow.Activate(); return; }

        _settingsWindow = new SettingsWindow();
        SuppressHide(true);

        _settingsWindow.Closed += (s, args) =>
        {
            _settingsWindow = null;
            SuppressHide(false);
            RefreshMainPage();
        };

        _settingsWindow.Activate();
    }

    /// <summary>打开帮助窗口（已展开则置前）。主窗口与 F1 共用。</summary>
    public void OpenHelp()
    {
        if (_helpWindow != null) { _helpWindow.Activate(); return; }

        _helpWindow = new HelpWindow();
        _helpWindow.Closed += (s, args) => _helpWindow = null;
        _helpWindow.Activate();
    }

    public void OpenAbout()
    {
        if (_aboutWindow != null) { _aboutWindow.Activate(); return; }

        _aboutWindow = new AboutWindow();
        SuppressHide(true);

        _aboutWindow.Closed += (s, args) =>
        {
            _aboutWindow = null;
            SuppressHide(false);
        };

        _aboutWindow.Activate();
    }

    public void OpenHistorySearch()
    {
        if (_historyWindow != null)
        {
            _historyWindow.Activate();
            return;
        }

        var page = new HistorySearchPage();

        var window = new Window
        {
            Title = Localization.Get("history.title"),
            Content = page,
        };

        App.TrackWindow(window);

        DisplayScale.ResizeLogical(window, HistoryWidthLogical, HistoryHeightLogical);

        var displayArea = DisplayScale.AppWindowFor(window) is { } historyWindow
            ? DisplayArea.GetFromWindowId(historyWindow.Id, DisplayAreaFallback.Primary)
            : null;

        if (displayArea != null && DisplayScale.AppWindowFor(window) is { } target)
        {
            var workArea = displayArea.WorkArea;
            var size = target.Size;
            target.Move(new PointInt32(
                workArea.X + (workArea.Width - size.Width) / 2,
                workArea.Y + (workArea.Height - size.Height) / 2));
        }

        page.CommandChosen += (command) =>
        {
            if (RootFrame.Content is MainPage mainPage)
                mainPage.SetInputText(command);
            window.Close();
            ShowWindow();
        };
        page.CloseRequested += () => window.Close();

        window.Closed += (s, args) =>
        {
            _historyWindow = null;
            if (_suppressHide) SuppressHide(false);
        };

        SuppressHide(true);
        _historyWindow = window;
        window.Activate();
    }
}

internal sealed class RelayCommand : ICommand
{
    private readonly Action _action;

    public RelayCommand(Action action) => _action = action;

    event EventHandler? ICommand.CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => _action();
}

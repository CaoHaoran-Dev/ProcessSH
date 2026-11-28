using System.Collections.Generic;
using Microsoft.UI.Xaml;
using ProcessSH.Models;
using ProcessSH.Services;
using ProcessSH.Utils;

namespace ProcessSH;

public partial class App : Application
{
    private HotkeyManager? _hotkey;

    /// <summary>主窗口：持有托盘与辅助窗口，只会隐藏不会关闭。</summary>
    public static MainWindow? PrimaryWindow { get; private set; }

    /// <summary>最近一次激活的窗口。全局热键、新建窗口都以它为基准。</summary>
    public static MainWindow? ActiveWindow { get; private set; }

    /// <summary>所有存活的主窗口（含已隐藏的主窗口）。</summary>
    public static List<MainWindow> AllWindows { get; } = new();

    /// <summary>所有跟踪的窗口（用于统一换材质）。</summary>
    public static List<Window> TrackedWindows { get; } = new();

    public static HotkeyManager? HotkeyInstance { get; private set; }

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var settings = AppSettings.Current;
        Localization.Current = settings.Language;

        var window = GetOrCreateMainWindow();

        if (!settings.HideWindowOnLaunch)
        {
            window.Activate();
        }
        else
        {
            window.HideWindow();

            // 内容不加载 => TaskbarIcon 的 Loaded 不触发 => 托盘图标不出现。
            // 用热键还能找回窗口，但没有图标等于没有可见入口，所以显式创建一次。
            window.EnsureTrayIcon();
        }

        window.DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                _hotkey = new HotkeyManager(window);
                HotkeyInstance = _hotkey;
                ApplyHotkey(settings.ToggleHotkey);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[App] Hotkey 初始化异常: {ex}");
            }
        });

        AppDomain.CurrentDomain.ProcessExit += (s, e) =>
        {
            _hotkey?.Dispose();
        };
    }

    public static MainWindow GetOrCreateMainWindow()
    {
        if (PrimaryWindow != null)
            return PrimaryWindow;

        var window = new MainWindow(isPrimary: true);
        PrimaryWindow = window;
        AllWindows.Add(window);
        ActiveWindow ??= window;
        return window;
    }

    /// <summary>新开一个独立会话窗口（对应 RunProcess 的 ⌘N）。</summary>
    public static MainWindow NewWindow()
    {
        GetOrCreateMainWindow();

        var window = new MainWindow(isPrimary: false);
        AllWindows.Add(window);
        ActiveWindow = window;

        window.Activate();
        window.ShowWindow();
        return window;
    }

    public static void RemoveWindow(MainWindow window)
    {
        AllWindows.Remove(window);

        if (ReferenceEquals(ActiveWindow, window))
        {
            ActiveWindow = AllWindows.LastOrDefault() ?? PrimaryWindow;
        }
    }

    public static void SetActive(MainWindow window) => ActiveWindow = window;

    /// <summary>热键目标：当前活动窗口，没有就退回主窗口。</summary>
    private static MainWindow? HotkeyTarget()
    {
        if (ActiveWindow != null)
        {
            if (!AllWindows.Contains(ActiveWindow)) ActiveWindow = null;
            else return ActiveWindow;
        }

        return PrimaryWindow;
    }

    public static bool ApplyHotkey(string hotkeyString)
    {
        if (HotkeyInstance == null || PrimaryWindow == null)
            return false;

        var parsed = HotkeyManager.Parse(hotkeyString);
        if (parsed == null) return false;

        var previous = AppSettings.Current.ToggleHotkey;

        var ok = HotkeyInstance.Register(
            parsed.Value.modifiers,
            parsed.Value.vk,
            () => HotkeyTarget()?.ToggleWindow());

        if (!ok && !string.Equals(previous, hotkeyString, StringComparison.Ordinal))
        {
            var oldParsed = HotkeyManager.Parse(previous);
            if (oldParsed != null)
            {
                HotkeyInstance.Register(
                    oldParsed.Value.modifiers,
                    oldParsed.Value.vk,
                    () => HotkeyTarget()?.ToggleWindow());
            }
        }

        return ok;
    }

    // ─── 窗口材质跟踪 ───

    /// <summary>
    /// 注册一个窗口。创建后立即应用当前材质，关闭时自动注销。
    /// </summary>
    public static void TrackWindow(Window window)
    {
        if (window == null) return;
        if (TrackedWindows.Contains(window)) return;

        TrackedWindows.Add(window);

        BackdropHelper.ApplyFromSettings(window);

        window.Closed += (_, _) =>
        {
            TrackedWindows.Remove(window);
        };
    }

    /// <summary>
    /// 把材质应用到所有跟踪的窗口 + 所有主窗口。
    /// </summary>
    public static void ApplyMaterialToAll(WindowMaterial material)
    {
        foreach (var window in TrackedWindows.ToList())
        {
            try { BackdropHelper.Apply(window, material); } catch { }
        }

        foreach (var window in AllWindows.ToList())
        {
            try { BackdropHelper.Apply(window, material); } catch { }
        }
    }
}

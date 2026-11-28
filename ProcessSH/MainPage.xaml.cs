using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using ProcessSH.Models;
using ProcessSH.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace ProcessSH;

public sealed partial class MainPage : Page
{
    private CommandViewModel? _viewModel;
    private MainWindow? _hostWindow;
    private bool _isLite;

    /// <summary>Lite 模式下 sudo 开启时的图标颜色。</summary>
    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush SudoBrush =
        new(Windows.UI.Color.FromArgb(255, 234, 148, 60));

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    private const int VK_CONTROL = 0x11;

    /// <summary>VK_OEM_COMMA：Windows.System.VirtualKey 没有对应的枚举名，只能按码值比较。</summary>
    private const int VK_OEM_COMMA = 0xBC;

    private static bool IsCtrlDown() => (GetKeyState(VK_CONTROL) & 0x8000) != 0;

    public MainPage()
    {
        InitializeComponent();
        _isLite = AppSettings.Current.MainUIMode == MainUIMode.Lite;
        ApplyLayoutMode();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hostWindow = FindHostWindow();

        _viewModel = new CommandViewModel();
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.WindowTitleChanged += OnWindowTitleChanged;

        SudoToggle.IsChecked = _viewModel.UseSudo;

        ApplyLocalization();
        Localization.LanguageChanged += ApplyLocalization;

        SessionBadge.Visibility = _viewModel.UsesSessionMode ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(SessionBadge,
            _viewModel.UsesSessionMode ? Localization.Get("session.badge.tooltip") : string.Empty);

        UpdateSudoVisual();
        OnWindowTitleChanged(_viewModel.WindowTitle);
        ApplyOutput(_viewModel.OutputText);

        _ = FocusInputAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Localization.LanguageChanged -= ApplyLocalization;

        if (_viewModel != null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.WindowTitleChanged -= OnWindowTitleChanged;
            _viewModel.Dispose();
            _viewModel = null;
        }
    }

    private MainWindow? FindHostWindow()
    {
        foreach (var window in App.AllWindows)
        {
            if (window.Content is FrameworkElement root && root.XamlRoot == this.XamlRoot)
                return window;
        }

        return App.PrimaryWindow;
    }

    // ─── 布局模式 ───

    /// <summary>
    /// Classic = 输入卡片 + sudo 行 + 输出区；Lite = 单行输入，有输出才长高。
    /// 界面模式只在新窗口生效（与 RunProcess 一致）。
    /// </summary>
    private void ApplyLayoutMode()
    {
        if (_isLite)
        {
            RootPanel.Padding = new Thickness(0);
            RootPanel.RowSpacing = 0;

            InputCard.Margin = new Thickness(6, 6, 6, 0);
            InputCard.Padding = new Thickness(12, 4, 6, 4);

            OptionsRow.Visibility = Visibility.Collapsed;

            OutputView.Margin = new Thickness(12, 0, 12, 6);
            HintBlock.Visibility = Visibility.Collapsed;
        }
        else
        {
            RootPanel.Padding = new Thickness(20);
            RootPanel.RowSpacing = 12;

            InputCard.Margin = new Thickness(0);
            InputCard.Padding = new Thickness(16, 8, 16, 8);

            OptionsRow.Visibility = Visibility.Visible;

            OutputView.Margin = new Thickness(0);
        }
    }

    private void ApplyLocalization()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            InputBox.PlaceholderText = Localization.Get("main.placeholder");
            SudoToggle.Content = Localization.Get("main.sudo");
            HintBlock.Text = Localization.Get("main.hint");
            ToolTipService.SetToolTip(CancelButton, Localization.Get("main.cancel.tooltip"));
            ToolTipService.SetToolTip(ClearButton, Localization.Get("main.clear.tooltip"));
            ToolTipService.SetToolTip(CopyButton, Localization.Get("main.copy.tooltip"));
            ToolTipService.SetToolTip(InputIcon, Localization.Get("main.sudo.hint"));
        });
    }

    /// <summary>设置窗口关闭后的轻量刷新：只同步设置，不重建视图模型（重建会关掉会话 shell）。</summary>
    public void Refresh()
    {
        if (_viewModel == null) return;

        _viewModel.UseSudo = AppSettings.Current.DefaultSudo;
        SudoToggle.IsChecked = _viewModel.UseSudo;

        ApplyLocalization();
        ApplyLayoutMode();
        UpdateSudoVisual();
        ApplyOutput(_viewModel.OutputText);
        _ = FocusInputAsync();
    }

    private void UpdateSudoVisual()
    {
        var sudo = _viewModel?.UseSudo == true;
        InputIcon.Foreground = sudo
            ? SudoBrush
            : (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
    }

    /// <summary>会话模式在后台读线程更新当前目录，标题必须回到 UI 线程再改。</summary>
    private void OnWindowTitleChanged(string title)
        => DispatcherQueue.TryEnqueue(() => _hostWindow?.ApplySessionTitle(title));

    // ─── 视图模型 → 控件 ───

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_viewModel == null) return;

        DispatcherQueue.TryEnqueue(() =>
        {
            switch (e.PropertyName)
            {
                case nameof(CommandViewModel.OutputText):
                    ApplyOutput(_viewModel.OutputText);
                    break;

                case nameof(CommandViewModel.IsRunning):
                    BusyRing.IsActive = _viewModel.IsRunning;
                    CancelButton.Visibility = _viewModel.IsRunning ? Visibility.Visible : Visibility.Collapsed;
                    InputBox.IsEnabled = !_viewModel.IsRunning;
                    break;

                case nameof(CommandViewModel.InputText):
                    if (InputBox.Text != _viewModel.InputText)
                        InputBox.Text = _viewModel.InputText;
                    break;

                case nameof(CommandViewModel.UseSudo):
                    if (SudoToggle.IsChecked != _viewModel.UseSudo)
                        SudoToggle.IsChecked = _viewModel.UseSudo;
                    UpdateSudoVisual();
                    break;
            }
        });
    }

    private void ApplyOutput(string text)
    {
        OutputView.Text = text;

        var hasOutput = !string.IsNullOrEmpty(text);
        OutputView.Visibility = hasOutput ? Visibility.Visible : Visibility.Collapsed;
        OutputDivider.Visibility = hasOutput && _isLite ? Visibility.Visible : Visibility.Collapsed;
        HintBlock.Visibility = hasOutput || _isLite ? Visibility.Collapsed : Visibility.Visible;
        CopyButton.Visibility = hasOutput ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = hasOutput ? Visibility.Visible : Visibility.Collapsed;

        if (hasOutput)
        {
            var lineCount = text.Split('\n').Length;
            _hostWindow?.ResizeForOutput(lineCount);
            OutputView.ScrollToEnd();
        }
        else
        {
            _hostWindow?.ResizeForOutput(0);
        }
    }

    // ─── 焦点 ───

    public async Task FocusInputAsync()
    {
        if (!InputBox.IsEnabled)
            InputBox.IsEnabled = true;

        for (int i = 0; i < 8; i++)
        {
            try
            {
                InputBox.Focus(FocusState.Programmatic);
                var inner = FindDescendant<TextBox>(InputBox);
                inner?.Focus(FocusState.Programmatic);

                if (InputBox.FocusState != FocusState.Unfocused ||
                    (inner != null && inner.FocusState != FocusState.Unfocused))
                {
                    return;
                }
            }
            catch { }

            await Task.Delay(40);
        }
    }

    public void FocusInput() => _ = FocusInputAsync();

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) return typed;

            var found = FindDescendant<T>(child);
            if (found != null) return found;
        }
        return null;
    }

    public void SetInputText(string text)
    {
        if (_viewModel == null) return;
        _viewModel.InputText = text;
        InputBox.Text = text;
        _ = FocusInputAsync();
    }

    // ─── 输入事件 ───

    private void InputBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        if (_viewModel == null) return;

        _viewModel.InputText = sender.Text;
        _viewModel.RequestSuggestions();

        sender.ItemsSource = _viewModel.Suggestions.ToList();
    }

    private async void InputBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (_viewModel == null) return;

        if (args.ChosenSuggestion is Suggestion chosen)
        {
            _viewModel.InputText = chosen.Text;
            sender.Text = chosen.Text;
            return;
        }

        _viewModel.InputText = sender.Text;

        // Ctrl+Enter = 本次以管理员身份执行（Lite 模式下的主要入口）
        var forceSudo = IsCtrlDown();
        await _viewModel.ExecuteCommandAsync(forceSudo);
    }

    private void InputBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is Suggestion suggestion)
            sender.Text = suggestion.Text;
    }

    private void InputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_viewModel == null) return;

        var ctrl = IsCtrlDown();

        // Ctrl+, ：设置（与托盘菜单里显示的快捷键一致）
        if (ctrl && (int)e.Key == VK_OEM_COMMA)
        {
            e.Handled = true;
            OpenSettingsWindow();
            return;
        }

        // F1：帮助
        if (e.Key == VirtualKey.F1)
        {
            e.Handled = true;
            OpenHelpWindow();
            return;
        }

        switch (e.Key)
        {
            // Ctrl+R：历史搜索
            case VirtualKey.R when ctrl:
                e.Handled = true;
                _hostWindow?.OpenHistorySearch();
                return;

            // Ctrl+N：新开一个会话窗口
            case VirtualKey.N when ctrl:
                e.Handled = true;
                App.NewWindow();
                return;

            // Ctrl+Space：展开补全
            case VirtualKey.Space when ctrl:
                e.Handled = true;
                _viewModel.InputText = InputBox.Text;
                _viewModel.RequestSuggestions();
                InputBox.ItemsSource = _viewModel.Suggestions.ToList();
                return;

            case VirtualKey.Tab:
                e.Handled = true;
                _viewModel.InputText = InputBox.Text;
                _viewModel.RequestSuggestions();
                InputBox.ItemsSource = _viewModel.Suggestions.ToList();
                return;

            case VirtualKey.Up:
            {
                e.Handled = true;

                if (_viewModel.Suggestions.Count > 0)
                {
                    _viewModel.SelectPrevious();
                    InputBox.ItemsSource = _viewModel.Suggestions.ToList();
                }
                else
                {
                    _viewModel.NavigateHistoryUp();
                    InputBox.Text = _viewModel.InputText;
                }
                return;
            }

            case VirtualKey.Down:
            {
                e.Handled = true;

                if (_viewModel.Suggestions.Count > 0)
                {
                    _viewModel.SelectNext();
                    InputBox.ItemsSource = _viewModel.Suggestions.ToList();
                }
                else
                {
                    _viewModel.NavigateHistoryDown();
                    InputBox.Text = _viewModel.InputText;
                }
                return;
            }

            // Esc：先收补全，已收起则隐藏窗口
            case VirtualKey.Escape:
                e.Handled = true;

                if (_viewModel.Suggestions.Count > 0)
                {
                    _viewModel.CloseSuggestions();
                    InputBox.ItemsSource = null;
                }
                else
                {
                    _hostWindow?.HideWindow();
                }
                return;
        }
    }

    // ─── 按钮 ───

    /// <summary>设置/帮助窗口统一交给主窗口托管，多窗口下不会开出多份副本。</summary>
    private void OpenSettingsWindow() => (App.PrimaryWindow ?? _hostWindow)?.OpenSettings();

    private void OpenHelpWindow() => (App.PrimaryWindow ?? _hostWindow)?.OpenHelp();

    private void CancelButton_Click(object sender, RoutedEventArgs e)
        => _viewModel?.CancelExecution();

    private void ClearButton_Click(object sender, RoutedEventArgs e)
        => _viewModel?.ClearOutput();

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel == null || string.IsNullOrEmpty(_viewModel.OutputText)) return;

        try
        {
            var dataPackage = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            dataPackage.SetText(_viewModel.OutputText);
            Clipboard.SetContent(dataPackage);
            Clipboard.Flush();
            _ = FocusInputAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[MainPage] Copy 失败: {ex.Message}");
        }
    }

    private void SudoToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_viewModel == null) return;

        _viewModel.UseSudo = SudoToggle.IsChecked == true;
        UpdateSudoVisual();
    }
}

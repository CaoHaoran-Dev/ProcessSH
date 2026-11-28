using System.Collections.ObjectModel;
using ProcessSH.Models;
using ProcessSH.Services;
using ProcessSH.Utils;

namespace ProcessSH.ViewModels;

/// <summary>
/// 主界面的视图模型。一个窗口一个实例，持有自己的执行器（以及会话模式下的常驻 pwsh），
/// 因此多窗口之间互不干扰：取消 A 窗口的命令不会误杀 B 窗口的进程。
/// </summary>
public sealed class CommandViewModel : IDisposable
{
    private readonly CommandHistory _history = CommandHistory.Shared;
    private readonly CommandExecutor _executor = new();
    private PersistentPwsh? _shell;

    private CancellationTokenSource? _currentCts;

    private int _historyIndex = -1;
    private List<string> _historyCommands = new();
    private string _currentInputBackup = string.Empty;

    private string _inputText = string.Empty;
    public string InputText
    {
        get => _inputText;
        set
        {
            if (_inputText == value) return;
            _inputText = value;
            OnPropertyChanged(nameof(InputText));
            ResetHistoryNavigation();
        }
    }

    private string _outputText = string.Empty;
    public string OutputText
    {
        get => _outputText;
        private set { _outputText = value; OnPropertyChanged(nameof(OutputText)); }
    }

    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        private set { _isRunning = value; OnPropertyChanged(nameof(IsRunning)); }
    }

    private bool _canCancel;
    public bool CanCancel
    {
        get => _canCancel;
        private set { _canCancel = value; OnPropertyChanged(nameof(CanCancel)); }
    }

    private bool _useSudo;
    public bool UseSudo
    {
        get => _useSudo;
        set { _useSudo = value; OnPropertyChanged(nameof(UseSudo)); }
    }

    public ObservableCollection<Suggestion> Suggestions { get; } = new();

    private int _selectedIndex;
    public int SelectedIndex
    {
        get => _selectedIndex;
        set { _selectedIndex = value; OnPropertyChanged(nameof(SelectedIndex)); }
    }

    /// <summary>当前工作目录。会话模式下会随 cd 变化，其余情况固定为设置里的默认目录。</summary>
    public string CurrentWorkingDirectory { get; private set; }

    /// <summary>本窗口是否跑在会话模式（常驻 pwsh）。</summary>
    public bool UsesSessionMode { get; private set; }

    /// <summary>窗口标题。会话模式下带当前目录。</summary>
    public string WindowTitle { get; private set; } = "ProcessSH";

    /// <summary>窗口标题变化（会话模式会带上当前目录）。</summary>
    public event Action<string>? WindowTitleChanged;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));

    public CommandViewModel()
    {
        var resolved = AppSettings.Current.ResolvedWorkingDirectory;
        if (string.IsNullOrWhiteSpace(resolved) || !Directory.Exists(resolved))
            resolved = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        CurrentWorkingDirectory = resolved;
        UseSudo = AppSettings.Current.DefaultSudo;

        if (AppSettings.Current.SessionModeEnabled)
            EnableSessionMode();

        UpdateWindowTitle();
    }

    // ─── 会话模式 ───

    private void EnableSessionMode()
    {
        var shell = new PersistentPwsh(CurrentWorkingDirectory);
        shell.WorkingDirectoryChanged += OnShellWorkingDirectoryChanged;
        shell.Crashed += OnShellCrashed;

        if (!shell.Start())
        {
            shell.WorkingDirectoryChanged -= OnShellWorkingDirectoryChanged;
            shell.Crashed -= OnShellCrashed;
            shell.Dispose();

            UsesSessionMode = false;
            OutputText = Localization.Get("session.start.failed");
            return;
        }

        _shell = shell;
        UsesSessionMode = true;
    }

    private void OnShellWorkingDirectoryChanged(string directory)
    {
        CurrentWorkingDirectory = directory;
        UpdateWindowTitle();
    }

    private void OnShellCrashed()
    {
        // 读线程回调：重建 shell 本身线程安全，界面更新交给 PropertyChanged 去调度。
        IsRunning = false;
        CanCancel = false;
        OutputText = Localization.Get("session.reset");

        if (_shell != null)
        {
            _shell.WorkingDirectoryChanged -= OnShellWorkingDirectoryChanged;
            _shell.Crashed -= OnShellCrashed;
            _shell.Dispose();
            _shell = null;
        }

        if (AppSettings.Current.SessionModeEnabled)
            EnableSessionMode();

        UpdateWindowTitle();
    }

    // ─── 执行 ───

    public async Task ExecuteCommandAsync(bool forceSudo = false)
    {
        var input = InputText.Trim();
        if (string.IsNullOrEmpty(input)) return;

        var runAsAdmin = forceSudo || UseSudo;
        var processed = PrepareCommand(input, out var expandedWorkflow, out var isInteractive);

        if (isInteractive)
        {
            IsRunning = false;
            CanCancel = false;
            OutputText = Localization.Get("error.interactive.command");
            return;
        }

        // 多行脚本不写回输入框（AutoSuggestBox 是单行控件），历史里也只记工作流名字。
        if (!expandedWorkflow && processed != input)
            InputText = processed;

        _history.Record(expandedWorkflow ? input : processed);
        ResetHistoryNavigation();

        IsRunning = true;
        CanCancel = true;
        OutputText = string.Empty;

        using var cts = new CancellationTokenSource();
        _currentCts = cts;

        try
        {
            if (runAsAdmin)
            {
                var sudo = await ElevatedRunner.ExecuteAsync(processed, CurrentWorkingDirectory, 10.0);
                OutputText = sudo.IsSuccess
                    ? sudo.Output
                    : "❌ " + WithExplanation(sudo.Output, isFailure: true);
                return;
            }

            if (_shell != null)
            {
                var session = await _shell.ExecuteAsync(processed, 10.0, cts.Token);

                if (session.IsCancelled)
                {
                    OutputText = Localization.Get("main.cancelled");
                    return;
                }

                if (session.IsTimeout)
                {
                    OutputText = session.Output;
                    return;
                }

                if (session.IsSuccess)
                {
                    OutputText = string.IsNullOrEmpty(session.Output)
                        ? Localization.Get("main.success.nooutput")
                        : session.Output;
                    return;
                }

                OutputText = string.IsNullOrEmpty(session.Output)
                    ? Localization.Get("main.exitcode", session.ExitCode)
                    : WithExplanation(session.Output, isFailure: true);
                return;
            }

            var result = await _executor.ExecuteAsync(processed, CurrentWorkingDirectory, 10.0, cts.Token);

            if (result.IsTimeout || result.IsCancelled)
            {
                OutputText = result.Output;
                return;
            }

            if (result.IsSuccess)
            {
                OutputText = string.IsNullOrEmpty(result.Output)
                    ? Localization.Get("main.success.nooutput")
                    : result.Output;
                return;
            }

            OutputText = string.IsNullOrEmpty(result.Output)
                ? Localization.Get("main.exitcode", result.ExitCode)
                : WithExplanation(result.Output, isFailure: true);
        }
        catch (OperationCanceledException)
        {
            OutputText = Localization.Get("main.cancelled");
        }
        catch (Exception ex)
        {
            OutputText = $"❌ {ex.Message}";
        }
        finally
        {
            IsRunning = false;
            CanCancel = false;
            _currentCts = null;
        }
    }

    /// <summary>
    /// 执行前的命令改写链：
    /// 可启动文件识别 → 自定义路径 → 工作流 → 别名。
    /// 顺序与 macOS 版一致（工作流在别名之前，工作流脚本内部仍可再用别名）。
    /// </summary>
    private static string PrepareCommand(string input, out bool expandedWorkflow, out bool isInteractive)
    {
        var processed = CommandPreprocessor.Process(input);
        processed = CommandPreprocessor.ResolveCustomPath(processed);

        var beforeWorkflow = processed;
        processed = CommandPreprocessor.ExpandWorkflow(processed);
        expandedWorkflow = !string.Equals(beforeWorkflow, processed, StringComparison.Ordinal);

        processed = CommandPreprocessor.ExpandAlias(processed);

        // 多行脚本不做交互式检测：里面有 for / if 时规则判断会误伤
        isInteractive = !processed.Contains('\n') && CommandPreprocessor.IsInteractive(processed);

        return processed;
    }

    /// <summary>失败时追加一句人话解释（可在设置里关掉）。</summary>
    private static string WithExplanation(string output, bool isFailure)
    {
        if (!isFailure || !AppSettings.Current.ExplainErrors) return output;

        var tip = ErrorClassifier.Explain(output);
        if (string.IsNullOrEmpty(tip)) return output;

        return string.IsNullOrEmpty(output) ? tip : output + Environment.NewLine + Environment.NewLine + "💡 " + tip;
    }

    public void CancelExecution()
    {
        if (!IsRunning) return;

        try { _currentCts?.Cancel(); } catch { }

        // 会话模式：卡住的命令没法用 Ctrl-C 打断，直接重启 shell；否则杀掉本次进程树。
        if (_shell != null)
        {
            _shell.InterruptCurrentCommand();
            UpdateWindowTitle();
        }
        else
        {
            _executor.CancelCurrent();
        }

        IsRunning = false;
        CanCancel = false;
        OutputText = Localization.Get("main.cancelled");
    }

    public void ClearOutput() => OutputText = string.Empty;

    public void ClearHistory()
    {
        _history.ClearAll();
        ResetHistoryNavigation();
        CloseSuggestions();
    }

    // ─── 补全 ───

    public void RequestSuggestions()
    {
        if (string.IsNullOrEmpty(InputText))
        {
            CloseSuggestions();
            return;
        }

        var suggester = new CommandSuggester(_history);
        var results = suggester.Suggest(InputText);

        Suggestions.Clear();
        foreach (var s in results) Suggestions.Add(s);
        SelectedIndex = 0;
    }

    public void SelectNext()
    {
        if (Suggestions.Count == 0) return;
        SelectedIndex = (SelectedIndex + 1) % Suggestions.Count;
    }

    public void SelectPrevious()
    {
        if (Suggestions.Count == 0) return;
        SelectedIndex = (SelectedIndex - 1 + Suggestions.Count) % Suggestions.Count;
    }

    public void ConfirmSelection()
    {
        if (SelectedIndex < 0 || SelectedIndex >= Suggestions.Count) return;
        ApplySuggestion(Suggestions[SelectedIndex]);
    }

    public void CloseSuggestions()
    {
        Suggestions.Clear();
        SelectedIndex = 0;
    }

    private void ApplySuggestion(Suggestion suggestion)
    {
        var words = InputText.Split(' ', StringSplitOptions.None);
        if (words.Length > 1)
        {
            var prefix = string.Join(' ', words.Take(words.Length - 1));
            InputText = prefix + " " + suggestion.Text;
        }
        else
        {
            InputText = suggestion.Text;
        }

        CloseSuggestions();
        ResetHistoryNavigation();
    }

    // ─── 历史导航（frecency）───

    public void NavigateHistoryUp()
    {
        if (_historyCommands.Count == 0)
        {
            _historyCommands = _history.GetAll()
                .OrderByDescending(e => e.Frecency)
                .Select(e => e.Command)
                .ToList();
            _currentInputBackup = InputText;
        }

        if (_historyCommands.Count == 0) return;

        if (_historyIndex == -1)
            _historyIndex = _historyCommands.Count - 1;
        else if (_historyIndex > 0)
            _historyIndex--;

        InputText = _historyCommands[_historyIndex];
    }

    public void NavigateHistoryDown()
    {
        if (_historyCommands.Count == 0) return;

        if (_historyIndex < _historyCommands.Count - 1 && _historyIndex >= 0)
        {
            _historyIndex++;
            InputText = _historyCommands[_historyIndex];
        }
        else if (_historyIndex == _historyCommands.Count - 1)
        {
            _historyIndex = -1;
            InputText = _currentInputBackup;
        }
    }

    private void ResetHistoryNavigation()
    {
        _historyIndex = -1;
        _historyCommands = new List<string>();
        _currentInputBackup = string.Empty;
    }

    private void UpdateWindowTitle()
    {
        WindowTitle = UsesSessionMode
            ? "ProcessSH — " + ShellQuoting.AbbreviateHome(CurrentWorkingDirectory)
            : "ProcessSH";

        WindowTitleChanged?.Invoke(WindowTitle);
    }

    public void Dispose()
    {
        if (_shell != null)
        {
            _shell.WorkingDirectoryChanged -= OnShellWorkingDirectoryChanged;
            _shell.Crashed -= OnShellCrashed;
            _shell.Dispose();
            _shell = null;
        }

        _currentCts?.Dispose();
        _currentCts = null;
    }
}

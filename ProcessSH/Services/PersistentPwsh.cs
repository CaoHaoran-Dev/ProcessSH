using System.Diagnostics;
using System.Text;
using ProcessSH.Models;

namespace ProcessSH.Services;

/// <summary>一次会话执行的产物。</summary>
public sealed record SessionExecOutcome(
    string Output,
    int ExitCode,
    string WorkingDirectory,
    bool IsTimeout,
    bool IsCancelled)
{
    public bool IsSuccess => !IsTimeout && !IsCancelled && ExitCode == 0;

    public static SessionExecOutcome Failed(string message, string cwd) =>
        new(message, -1, cwd, false, false);

    public static SessionExecOutcome Cancelled(string cwd) =>
        new(string.Empty, -1, cwd, false, true);
}

/// <summary>
/// 会话模式：一个常驻的 pwsh 进程，命令通过 stdin 送进去执行。
/// <para>
/// 与 macOS 版 <c>PersistentShell</c> 同一套协议：stdin 先发本轮 marker，再把整段脚本
/// 包在 BEGIN/END 定界符之间；bootstrap 收到 END 后把整段内容 <c>dot-source</c> 进当前作用域，
/// 然后把 <c>marker:退出码:当前目录</c> 写回 stdout。这样
/// </para>
/// <list type="bullet">
///   <item>支持多行结构（for / if / try / here-string）；</item>
///   <item><c>cd</c>、<c>$env:X</c> 以及普通变量都能跨命令保留（dot-source 复用同一作用域）；</item>
///   <item>退出码和当前目录随结果一起回传，不需要额外探测。</item>
/// </list>
/// </summary>
public sealed class PersistentPwsh : IDisposable
{
    private const string MarkerSetPrefix = "__PSH_MARKER_SET__ ";
    private const string BeginDelimiter = "__PSH_BEGIN__";
    private const string EndDelimiter = "__PSH_END__";
    private const int MaxOutputSize = 10 * 1024 * 1024;

    private readonly object _sync = new();
    private readonly object _lifecycleLock = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    private Process? _process;
    private readonly StringBuilder _stdout = new();
    private readonly StringBuilder _stderr = new();
    private TaskCompletionSource<SessionExecOutcome>? _pending;
    private string _pendingMarker = string.Empty;

    /// <summary>增量扫描游标：已扫描到 _stdout 的哪个位置。</summary>
    private int _scanFrom;

    private bool _disposed;

    /// <summary>该会话当前所在目录，随每条命令的 marker 更新。</summary>
    public string CurrentWorkingDirectory { get; private set; }

    /// <summary>常驻 shell 是否还活着。</summary>
    public bool IsAlive
    {
        get
        {
            lock (_sync)
            {
                return _process is { HasExited: false };
            }
        }
    }

    /// <summary>当前目录变化（cd 之后触发），用于刷新窗口标题。</summary>
    public event Action<string>? WorkingDirectoryChanged;

    /// <summary>shell 异常退出（非主动重启），调用方应提示并重建会话。</summary>
    public event Action? Crashed;

    public PersistentPwsh(string initialWorkingDirectory)
    {
        CurrentWorkingDirectory = string.IsNullOrWhiteSpace(initialWorkingDirectory) ||
                                   !Directory.Exists(initialWorkingDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : initialWorkingDirectory;
    }

    // ─── 生命周期 ───

    public bool Start()
    {
        if (_disposed) return false;

        Process process;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = CommandExecutor.ResolvePwshPath(),
                Arguments = $"-NoLogo -NoProfile -NonInteractive -EncodedCommand {EncodeBootstrap()}",
                WorkingDirectory = CurrentWorkingDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            var customPath = PathStore.Shared.CustomPathString();
            if (!string.IsNullOrEmpty(customPath))
            {
                var existing = startInfo.Environment.TryGetValue("PATH", out var p) ? p : string.Empty;
                startInfo.Environment["PATH"] = string.IsNullOrEmpty(existing)
                    ? customPath
                    : existing + ";" + customPath;
            }

            startInfo.Environment["TERM"] = "xterm-256color";
            startInfo.Environment["COLORTERM"] = "truecolor";

            process = new Process { StartInfo = startInfo };
            process.Start();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[PersistentPwsh] 启动失败: {ex.Message}");
            return false;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                TryKill(process);
                return false;
            }
            _process = process;
            _stdout.Clear();
            _stderr.Clear();
        }

        _ = PumpStreamAsync(process, process.StandardOutput, isStdout: true);
        _ = PumpStreamAsync(process, process.StandardError, isStdout: false);
        return true;
    }

    /// <summary>
    /// 重建 shell。取消与超时可能同时触发，这里串行化，避免连开两个 pwsh 留下孤儿进程。
    /// </summary>
    public bool Restart()
    {
        lock (_lifecycleLock)
        {
            StopProcess();
            return Start();
        }
    }

    private void StopProcess()
    {
        Process? process;
        TaskCompletionSource<SessionExecOutcome>? pending;

        lock (_sync)
        {
            process = _process;
            _process = null;           // 先摘引用，旧进程退出时就不会被当成"崩溃"
            pending = _pending;
            _pending = null;
            _pendingMarker = string.Empty;
            _scanFrom = 0;
        }

        pending?.TrySetResult(SessionExecOutcome.Failed(
            Localization.Get("session.restarting"), CurrentWorkingDirectory));

        if (process == null) return;
        TryKill(process);
        try { process.Dispose(); } catch { }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        lock (_lifecycleLock)
        {
            StopProcess();
        }

        _gate.Dispose();
    }

    // ─── 执行 ───

    /// <summary>在当前会话里执行一段脚本。返回时已带回退出码与当前目录。</summary>
    public async Task<SessionExecOutcome> ExecuteAsync(
        string command,
        double timeoutSeconds,
        CancellationToken cancellationToken)
    {
        if (_disposed)
            return SessionExecOutcome.Failed(Localization.Get("session.not.started"), CurrentWorkingDirectory);

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return SessionExecOutcome.Cancelled(CurrentWorkingDirectory);
        }

        try
        {
            if (!IsAlive && !Start())
                return SessionExecOutcome.Failed(Localization.Get("session.not.started"), CurrentWorkingDirectory);

            var marker = "__PSH_DONE_" + Guid.NewGuid().ToString("N") + "__";
            var tcs = new TaskCompletionSource<SessionExecOutcome>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            Process? process;
            lock (_sync)
            {
                if (_process == null)
                    return SessionExecOutcome.Failed(Localization.Get("session.not.started"), CurrentWorkingDirectory);

                process = _process;
                _pending = tcs;
                _pendingMarker = marker;
                _stdout.Clear();
                _stderr.Clear();
                _scanFrom = 0;
            }

            try
            {
                var stdin = process.StandardInput;
                stdin.WriteLine(MarkerSetPrefix + marker);
                stdin.WriteLine(BeginDelimiter);
                foreach (var line in command.Replace("\r\n", "\n").Split('\n'))
                    stdin.WriteLine(line);
                stdin.WriteLine(EndDelimiter);
                stdin.Flush();
            }
            catch (Exception ex)
            {
                lock (_sync)
                {
                    _pending = null;
                    _pendingMarker = string.Empty;
                }
                Restart();
                return SessionExecOutcome.Failed(ex.Message, CurrentWorkingDirectory);
            }

            var delayTask = Task.Delay(TimeSpan.FromSeconds(timeoutSeconds), cancellationToken);
            var finished = await Task.WhenAny(tcs.Task, delayTask).ConfigureAwait(false);

            if (finished == tcs.Task)
                return await tcs.Task.ConfigureAwait(false);

            // 超时或取消：卡住的 PS 命令没法用 Ctrl-C 打断，直接硬重启 shell。
            lock (_sync)
            {
                _pending = null;
                _pendingMarker = string.Empty;
            }

            var cancelled = cancellationToken.IsCancellationRequested;
            Restart();

            return cancelled
                ? SessionExecOutcome.Cancelled(CurrentWorkingDirectory)
                : new SessionExecOutcome(
                    Localization.Get("main.timeout", timeoutSeconds),
                    -1, CurrentWorkingDirectory, IsTimeout: true, IsCancelled: false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>打断当前命令：杀掉 shell 并重建（会话状态会被重置）。</summary>
    public void InterruptCurrentCommand()
    {
        if (!IsAlive) return;
        Restart();
    }

    // ─── 输出泵 ───

    private async Task PumpStreamAsync(Process process, StreamReader reader, bool isStdout)
    {
        var buffer = new char[8192];
        try
        {
            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length)).ConfigureAwait(false);
                if (read <= 0) break;

                var chunk = new string(buffer, 0, read);
                if (isStdout) OnStdout(chunk);
                else OnStderr(chunk);
            }
        }
        catch
        {
            // 进程被杀时读取会抛异常，属于正常收尾。
        }

        HandleShellEnded(process);
    }

    private void OnStderr(string chunk)
    {
        lock (_sync)
        {
            if (_stderr.Length + chunk.Length <= MaxOutputSize)
                _stderr.Append(chunk);
        }
    }

    private void OnStdout(string chunk)
    {
        TaskCompletionSource<SessionExecOutcome>? completed = null;
        SessionExecOutcome? outcome = null;
        string? cwdChangedTo = null;

        lock (_sync)
        {
            if (_stdout.Length + chunk.Length <= MaxOutputSize)
                _stdout.Append(chunk);
            else if (!_stdout.ToString().Contains("[output truncated]", StringComparison.Ordinal))
                _stdout.Append("\n[output truncated]\n");

            if (_pending == null || _pendingMarker.Length == 0)
            {
                _scanFrom = _stdout.Length;
                return;
            }

            // 增量扫描：只回看 marker 长度 + 换行那一点点重叠区，
            // 避免每来一块就把整段输出重新 ToString（大输出下是 O(n²)）。
            var overlap = _pendingMarker.Length + 4;
            var from = Math.Max(0, _scanFrom - overlap);
            var window = _stdout.ToString(from, _stdout.Length - from);
            var indexInWindow = window.IndexOf("\n" + _pendingMarker + ":", StringComparison.Ordinal);
            if (indexInWindow < 0)
            {
                _scanFrom = _stdout.Length;
                return;
            }

            // marker 前面强制有一个换行，所以 markerIndex 指向 marker 的首字符
            var markerIndex = from + indexInWindow + 1;

            var lineEnd = -1;
            for (var i = markerIndex; i < _stdout.Length; i++)
            {
                if (_stdout[i] != '\n') continue;
                lineEnd = i;
                break;
            }

            // marker 行还没收全，等下一个 chunk
            if (lineEnd < 0)
            {
                _scanFrom = Math.Max(0, markerIndex);
                return;
            }

            var line = _stdout.ToString(markerIndex, lineEnd - markerIndex);
            var rest = line.Length > _pendingMarker.Length + 1
                ? line.Substring(_pendingMarker.Length + 1)
                : string.Empty;

            var exitCode = 0;
            var cwd = CurrentWorkingDirectory;
            var separator = rest.IndexOf(':');
            if (separator > 0)
            {
                int.TryParse(rest.AsSpan(0, separator), out exitCode);
                var parsedCwd = rest.Substring(separator + 1);
                if (!string.IsNullOrWhiteSpace(parsedCwd)) cwd = parsedCwd;
            }

            var output = _stdout.ToString(0, markerIndex).TrimEnd('\r', '\n');
            var errorText = _stderr.ToString().TrimEnd('\r', '\n');
            if (errorText.Length > 0)
                output = output.Length > 0 ? output + Environment.NewLine + errorText : errorText;

            _stdout.Remove(0, lineEnd + 1);
            _stderr.Clear();
            _scanFrom = 0;

            if (!string.Equals(CurrentWorkingDirectory, cwd, StringComparison.OrdinalIgnoreCase))
            {
                CurrentWorkingDirectory = cwd;
                cwdChangedTo = cwd;
            }

            completed = _pending;
            _pending = null;
            _pendingMarker = string.Empty;
            outcome = new SessionExecOutcome(output, exitCode, cwd, false, false);
        }

        if (cwdChangedTo != null)
            WorkingDirectoryChanged?.Invoke(cwdChangedTo);

        completed?.TrySetResult(outcome!);
    }

    private void HandleShellEnded(Process process)
    {
        TaskCompletionSource<SessionExecOutcome>? pending;
        bool shouldNotify;

        lock (_sync)
        {
            // 主动 Restart / Dispose 时 _process 已被摘掉，这里直接静默返回
            if (!ReferenceEquals(_process, process)) return;

            _process = null;
            pending = _pending;
            _pending = null;
            _pendingMarker = string.Empty;
            shouldNotify = !_disposed;
        }

        pending?.TrySetResult(SessionExecOutcome.Failed(
            Localization.Get("session.ended"), CurrentWorkingDirectory));

        if (shouldNotify)
            Crashed?.Invoke();
    }

    // ─── bootstrap ───

    private static string EncodeBootstrap()
    {
        // pwsh 要求 UTF-16LE 的 Base64，和 CommandExecutor 传命令的方式保持一致。
        var bytes = Encoding.Unicode.GetBytes(BootstrapScript);
        return Convert.ToBase64String(bytes);
    }

    /// <summary>
    /// stdin 循环：读 marker 设置 → 读 BEGIN..END 之间的整段脚本 → dot-source 到本作用域
    /// → 回写 marker:退出码:当前目录。
    /// <para>两个关键点：</para>
    /// <list type="number">
    ///   <item>dot-source（<c>. ([scriptblock]::Create(...))</c>）是变量能跨命令保留的关键；</item>
    ///   <item>执行期临时把 <c>$ErrorActionPreference</c> 设为 Stop 并把异常写回 stdout。
    ///         否则 PowerShell 的 error 流会被宿主包成 CLIXML 塞进 stderr，既脏又拿不到退出码。</item>
    /// </list>
    /// </summary>
    private const string BootstrapScript = """
$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8
try { $PSStyle.OutputRendering = 'Ansi' } catch { }

$__psh_marker = ''
$__psh_prefix_len = '__PSH_MARKER_SET__ '.Length

while ($true) {
    $__psh_line = [Console]::In.ReadLine()
    if ($null -eq $__psh_line) { break }

    if ($__psh_line.StartsWith('__PSH_MARKER_SET__ ')) {
        $__psh_marker = $__psh_line.Substring($__psh_prefix_len)
        continue
    }

    if ($__psh_line -eq '__PSH_BEGIN__') {
        $__psh_sb = [System.Text.StringBuilder]::new()
        while ($true) {
            $__psh_body = [Console]::In.ReadLine()
            if ($null -eq $__psh_body) { break }
            if ($__psh_body -eq '__PSH_END__') { break }
            [void]$__psh_sb.AppendLine($__psh_body)
        }

        $global:LASTEXITCODE = 0
        $__psh_err = $null
        try {
            $ErrorActionPreference = 'Stop'
            . ([scriptblock]::Create($__psh_sb.ToString()))
        } catch {
            $__psh_err = $_
        }

        $__psh_code = $global:LASTEXITCODE
        if ($null -ne $__psh_err) {
            [Console]::Out.WriteLine($__psh_err.ToString())
            if ($null -eq $__psh_code -or $__psh_code -eq 0) { $__psh_code = 1 }
        }
        if ($null -eq $__psh_code) { $__psh_code = 0 }
        $__psh_cwd = (Get-Location).ProviderPath

        [Console]::Out.Write("`n" + $__psh_marker + ':' + $__psh_code + ':' + $__psh_cwd + "`n")
        [Console]::Out.Flush()
    }
}
""";
}

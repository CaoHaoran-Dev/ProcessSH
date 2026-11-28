using System.Text.RegularExpressions;
using ProcessSH.Models;

namespace ProcessSH.Utils;

/// <summary>命令失败的常见类型。</summary>
public enum CommandErrorKind
{
    None,
    CommandNotFound,
    PermissionDenied,
    NeedsAdmin,
    FileNotFound,
    Network,
    Disk,
    Syntax,
    NeedsTerminal,
}

/// <summary>
/// 把 pwsh / cmd 的原始报错归类，并给出一句人话解释。
/// 对齐 RunProcess 的 ErrorClassifier：只做纯文本匹配，不执行任何东西。
/// </summary>
public static class ErrorClassifier
{
    // 提取"找不到命令"里的命令名。Windows cmd、PowerShell 及中文提示各一套写法。
    private static readonly Regex[] CommandNamePatterns =
    {
        new(@"term\s+'([^']+)'\s+is not recognized", RegexOptions.IgnoreCase),
        new(@"'([^']+)'\s+is not recognized", RegexOptions.IgnoreCase),
        new(@"无法将[“""]([^”""]+)[”""]项识别为", RegexOptions.IgnoreCase),
        new(@"'([^']+)'\s*不是内部或外部命令", RegexOptions.IgnoreCase),
    };

    private static readonly string[] CommandNotFoundNeedles =
    {
        "is not recognized as an internal or external command",
        "is not recognized as the name of a cmdlet",
        "commandnotfoundexception",
        "is not recognized",
        "无法将",
        "项识别为",
        "不是内部或外部命令",
        "找不到命令",
        "command not found",
    };

    private static readonly string[] PermissionNeedles =
    {
        "access is denied",
        "access denied",
        "拒绝访问",
        "unauthorizedaccessexception",
        "permission denied",
        "operation not permitted",
        "cannot access the file",
        "权限不足",
    };

    private static readonly string[] AdminNeedles =
    {
        "requires elevation",
        "requires administrator",
        "run as administrator",
        "elevated privileges",
        "administrator privileges",
        "must be elevated",
        "需要提升",
        "以管理员身份运行",
    };

    private static readonly string[] FileNotFoundNeedles =
    {
        "cannot find path",
        "cannot find drive",
        "itemnotfoundexception",
        "the system cannot find the file",
        "the system cannot find the path",
        "no such file or directory",
        "does not exist",
        "找不到路径",
        "找不到驱动器",
        "不存在",
    };

    private static readonly string[] NetworkNeedles =
    {
        "could not resolve host",
        "no such host is known",
        "name or service not known",
        "connection refused",
        "connection timed out",
        "connection reset",
        "network is unreachable",
        "no route to host",
        "the network path was not found",
        "could not connect",
        "failed to connect",
        "无法解析",
        "连接被拒绝",
        "连接超时",
        "网络路径",
    };

    private static readonly string[] DiskNeedles =
    {
        "not enough space",
        "disk is full",
        "no space left",
        "quota exceeded",
        "insufficient disk",
        "磁盘空间不足",
        "空间不足",
    };

    private static readonly string[] SyntaxNeedles =
    {
        "parsererror",
        "unexpected token",
        "missing closing",
        "missing terminator",
        "is not a valid",
        "unexpected end of",
        "表达式或语句中包含意外的标记",
        "缺少终止符",
        "意外的标记",
        "语法",
    };

    private static readonly string[] TerminalNeedles =
    {
        "not a terminal",
        "requires a tty",
        "no tty present",
        "stdin is not a tty",
        "cannot be run in this context",
        "can't be run in this context",
    };

    /// <summary>命令是否因为"需要交互式终端"而失败。</summary>
    public static bool IsTTYError(string raw)
    {
        var lower = AnsiStripper.Strip(raw ?? string.Empty).ToLowerInvariant();
        return TerminalNeedles.Any(lower.Contains);
    }

    public static CommandErrorKind Classify(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return CommandErrorKind.None;

        var text = AnsiStripper.Strip(raw).ToLowerInvariant();

        // 顺序有意义："需要管理员"比泛化的 permission 更具体
        if (ContainsAny(text, AdminNeedles)) return CommandErrorKind.NeedsAdmin;
        if (ContainsAny(text, CommandNotFoundNeedles)) return CommandErrorKind.CommandNotFound;
        if (ContainsAny(text, PermissionNeedles)) return CommandErrorKind.PermissionDenied;
        if (ContainsAny(text, FileNotFoundNeedles)) return CommandErrorKind.FileNotFound;
        if (ContainsAny(text, NetworkNeedles)) return CommandErrorKind.Network;
        if (ContainsAny(text, DiskNeedles)) return CommandErrorKind.Disk;
        if (ContainsAny(text, SyntaxNeedles)) return CommandErrorKind.Syntax;
        if (ContainsAny(text, TerminalNeedles)) return CommandErrorKind.NeedsTerminal;

        return CommandErrorKind.None;
    }

    /// <summary>
    /// 返回追加在错误输出后的一行解释；无匹配时返回空串。
    /// 调用方负责换行拼接。
    /// </summary>
    public static string Explain(string? raw)
    {
        var kind = Classify(raw);
        if (kind == CommandErrorKind.None) return string.Empty;

        return kind switch
        {
            CommandErrorKind.CommandNotFound => Localization.Get("error.explain.notfound", ExtractCommandName(raw)),
            CommandErrorKind.PermissionDenied => Localization.Get("error.explain.permission"),
            CommandErrorKind.NeedsAdmin => Localization.Get("error.explain.admin"),
            CommandErrorKind.FileNotFound => Localization.Get("error.explain.nofile"),
            CommandErrorKind.Network => Localization.Get("error.explain.network"),
            CommandErrorKind.Disk => Localization.Get("error.explain.disk"),
            CommandErrorKind.Syntax => Localization.Get("error.explain.syntax"),
            CommandErrorKind.NeedsTerminal => Localization.Get("error.explain.terminal"),
            _ => string.Empty,
        };
    }

    /// <summary>尽力从报错里抽出命令名，抽不到时返回 "(?)"。</summary>
    public static string ExtractCommandName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "(?)";

        var text = AnsiStripper.Strip(raw);
        foreach (var pattern in CommandNamePatterns)
        {
            var match = pattern.Match(text);
            if (match.Success && match.Groups.Count > 1)
            {
                var candidate = match.Groups[1].Value.Trim();
                if (candidate.Length > 0 && candidate.Length <= 120)
                    return candidate;
            }
        }

        return "(?)";
    }

    private static bool ContainsAny(string text, string[] needles)
        => needles.Any(text.Contains);
}

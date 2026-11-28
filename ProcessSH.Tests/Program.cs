using ProcessSH.Models;
using ProcessSH.Utils;
using ProcessSH.Views;

// ─────────────────────────────────────────────────────────────
// ProcessSH 纯逻辑测试宿主
//   运行：dotnet run --project ProcessSH.Tests
//   退出码：0 = 全部通过，1 = 有失败
// 只覆盖不依赖 UI / 不写用户数据的逻辑，所以可以随时在 CI 或本地跑。
// ─────────────────────────────────────────────────────────────

var passed = 0;
var failed = 0;

void Section(string title) => Console.WriteLine($"\n── {title} ──");

void Check(string name, bool condition, string? detail = null)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"  PASS  {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"  FAIL  {name}{(detail == null ? "" : $"   ({detail})")}");
    }
}

void CheckEqual<T>(string name, T expected, T actual)
    => Check(name, EqualityComparer<T>.Default.Equals(expected, actual), $"expected={expected}, actual={actual}");

// ─────────────────────────────────────────────────────────────
// ShellQuoting：PowerShell 单引号是最安全的包裹方式
// ─────────────────────────────────────────────────────────────
Section("ShellQuoting");

CheckEqual("QuotePowerShell 单引号翻倍", "'a''b'", ShellQuoting.QuotePowerShell("a'b"));
CheckEqual("QuotePowerShell 空串", "''", ShellQuoting.QuotePowerShell(""));
CheckEqual("QuoteCmd 转义双引号", "\"a\\\"b\"", ShellQuoting.QuoteCmd("a\"b"));
CheckEqual("Quote 普通路径不加引号", @"C:\Windows\notepad.exe", ShellQuoting.Quote(@"C:\Windows\notepad.exe"));
CheckEqual("Quote 含空格加单引号", "'C:\\Program Files\\a.exe'", ShellQuoting.Quote(@"C:\Program Files\a.exe"));
CheckEqual("QuoteAll 用空格连接", "'a b' c", ShellQuoting.QuoteAll(new[] { "a b", "c" }));
CheckEqual("AbbreviateHome 把主目录缩成 %USERPROFILE%",
    "%USERPROFILE%",
    ShellQuoting.AbbreviateHome(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
CheckEqual("ExpandEnv 展开 %TEMP%",
    Environment.GetEnvironmentVariable("TEMP"),
    ShellQuoting.ExpandEnv("%TEMP%"));

// ─────────────────────────────────────────────────────────────
// TrayMenuMetrics：窗口尺寸必须严丝合缝（"显示不满"的回归测试）
// ─────────────────────────────────────────────────────────────
Section("TrayMenuMetrics");

// 7 项 × 32 + 2 分隔 × 9 + 8 间距 + 10 内边距 = 260
CheckEqual("7 项 + 2 分隔 = 260", 260.0, TrayMenuMetrics.Height(7, 2));
CheckEqual("3 项无分隔 = 96+2+10", 108.0, TrayMenuMetrics.Height(3, 0));
CheckEqual("只有 2 条分隔 = 18+1+10", 29.0, TrayMenuMetrics.Height(0, 2));
CheckEqual("负数按 0 处理，只剩内边距", 10.0, TrayMenuMetrics.Height(-3, -2));
Check("高度随条目单调递增", TrayMenuMetrics.Height(5, 0) < TrayMenuMetrics.Height(6, 0));
CheckEqual("相邻两行差 = 行高 + 间距", TrayMenuMetrics.RowHeight + TrayMenuMetrics.ItemSpacing,
    TrayMenuMetrics.Height(6, 0) - TrayMenuMetrics.Height(5, 0));

CheckEqual("宽度量不到时用兜底值", TrayMenuMetrics.FallbackWidth, TrayMenuMetrics.Width(double.NaN));
CheckEqual("宽度过小被抬到最小宽度", TrayMenuMetrics.MinWidth, TrayMenuMetrics.Width(100));
CheckEqual("宽度 = 内容 + 内边距", 190.0, TrayMenuMetrics.Width(180));
CheckEqual("宽度过宽被压到上限", TrayMenuMetrics.MaxWidth, TrayMenuMetrics.Width(9999));

// ─────────────────────────────────────────────────────────────
// TrayMenuMetrics.Place：菜单要弹在托盘（任务栏）上方
//   工作区 1920×1040（不含底部 40px 任务栏），菜单 242×260，缝隙 2
// ─────────────────────────────────────────────────────────────
Section("TrayMenuMetrics.Place");

const int WorkW = 1920, WorkH = 1040, MenuW = 242, MenuH = 260, GapPx = 2;

// 光标落在任务栏上（y 超过工作区底边）—— 托盘菜单的常态
var onTaskbar = TrayMenuMetrics.Place(900, 1050, MenuW, MenuH, 0, 0, WorkW, WorkH, GapPx);
CheckEqual("贴任务栏上沿：缺口只留 gap", WorkH - GapPx, onTaskbar.Y + MenuH);
CheckEqual("左边缘对齐光标", 900, onTaskbar.X);

// 托盘在右下角：右边缘越界要被收回
var bottomRight = TrayMenuMetrics.Place(1800, 1060, MenuW, MenuH, 0, 0, WorkW, WorkH, GapPx);
CheckEqual("贴右边时收回工作区内", WorkW, bottomRight.X + MenuW);
CheckEqual("仍在任务栏上方", WorkH - GapPx, bottomRight.Y + MenuH);

// 光标不在任务栏、下方还有空间 → 向下展开
var below = TrayMenuMetrics.Place(100, 100, MenuW, MenuH, 0, 0, WorkW, WorkH, GapPx);
CheckEqual("下方有空间则向下展开 Y", 100 + GapPx, below.Y);

// 光标不在任务栏、下方放不下 → 向上翻
var flipped = TrayMenuMetrics.Place(100, 900, MenuW, MenuH, 0, 0, WorkW, WorkH, GapPx);
CheckEqual("下方放不下则向上翻 Y", 900 - MenuH - GapPx, flipped.Y);

// 贴左边界
var leftEdge = TrayMenuMetrics.Place(-50, 1050, MenuW, MenuH, 0, 0, WorkW, WorkH, GapPx);
CheckEqual("贴左边不越界", 0, leftEdge.X);

// 菜单比工作区还高（退化情况）：贴顶而不是跑到屏幕外
var tooTall = TrayMenuMetrics.Place(900, 260, MenuW, 400, 0, 0, WorkW, 200, GapPx);
Check("超高菜单贴顶", tooTall.Y == 0, $"Y={tooTall.Y}");

// 多显示器：工作区不在原点
var secondary = TrayMenuMetrics.Place(2400, 1070, MenuW, MenuH, 1920, 0, WorkW, WorkH, GapPx);
CheckEqual("副屏：X 跟随光标", 2400, secondary.X);
CheckEqual("副屏：Y 仍在任务栏上方", WorkH - GapPx, secondary.Y + MenuH);

// ─────────────────────────────────────────────────────────────
// AnsiStripper：去掉 ANSI 颜色，ErrorClassifier 依赖它
// ─────────────────────────────────────────────────────────────
Section("AnsiStripper");

CheckEqual("去掉 SGR 颜色", "hello", AnsiStripper.Strip("\u001b[31mhello\u001b[0m"));
CheckEqual("去掉 256 色与真彩色",
    "ab",
    AnsiStripper.Strip("\u001b[38;5;196ma\u001b[38;2;1;2;3mb\u001b[0m"));
CheckEqual("没有转义序列时原样返回", "plain text", AnsiStripper.Strip("plain text"));
CheckEqual("空串返回空串", string.Empty, AnsiStripper.Strip(""));
CheckEqual("null 返回空串", string.Empty, AnsiStripper.Strip(null!));
CheckEqual("保留非 SGR 的 ESC 序列", "\u001b[2Jx", AnsiStripper.Strip("\u001b[2Jx"));

// ─────────────────────────────────────────────────────────────
// ScaleMath：逻辑单位 → 物理像素
// ─────────────────────────────────────────────────────────────
Section("ScaleMath");

CheckEqual("100% 不缩放", 520, ScaleMath.ToPixels(520, 1.0));
CheckEqual("125% 缩放", 650, ScaleMath.ToPixels(520, 1.25));
CheckEqual("150% 缩放", 780, ScaleMath.ToPixels(520, 1.5));
CheckEqual("Lite 基高 56 @150%", 84, ScaleMath.ToPixels(56, 1.5));
CheckEqual("0 返回 0", 0, ScaleMath.ToPixels(0, 1.0));
CheckEqual("负数返回 0", 0, ScaleMath.ToPixels(-10, 1.5));
CheckEqual("非法缩放系数退化为 1.0", 10, ScaleMath.ToPixels(10, double.NaN));

// ─────────────────────────────────────────────────────────────
// CommandPreprocessor：可启动文件识别 + 交互式命令拦截
// ─────────────────────────────────────────────────────────────
Section("CommandPreprocessor.Process");

CheckEqual(".exe 变成 Start-Process", "Start-Process 'notepad.exe'", CommandPreprocessor.Process("notepad.exe"));
CheckEqual(".exe 全路径", @"Start-Process 'C:\Windows\notepad.exe'",
    CommandPreprocessor.Process(@"C:\Windows\notepad.exe"));
CheckEqual(".lnk 加引号后 Start-Process", @"Start-Process 'C:\a b\app.lnk'",
    CommandPreprocessor.Process(@"""C:\a b\app.lnk"""));
CheckEqual(".ps1 用调用运算符", @"& 'script.ps1'", CommandPreprocessor.Process("script.ps1"));
CheckEqual("已经是 start 不改写", @"start notepad", CommandPreprocessor.Process("start notepad"));
CheckEqual("已经是 explorer 不改写", "explorer .", CommandPreprocessor.Process("explorer ."));
CheckEqual("Invoke-Item 不改写", "Invoke-Item x", CommandPreprocessor.Process("Invoke-Item x"));
CheckEqual("普通命令不改写", "git status", CommandPreprocessor.Process("  git status  "));

Section("CommandPreprocessor.IsInteractive");

Check("vim 是交互式", CommandPreprocessor.IsInteractive("vim"));
Check("vim 带参数仍是交互式", CommandPreprocessor.IsInteractive("vim file.txt"));
Check("管道后不再算交互式", !CommandPreprocessor.IsInteractive("vim | more"));
Check("重定向后不再算交互式", !CommandPreprocessor.IsInteractive("vim > out.txt"));
Check("less 是交互式", CommandPreprocessor.IsInteractive("less log.txt"));
Check("python 是交互式", CommandPreprocessor.IsInteractive("python script.py"));
Check("普通命令不是交互式", !CommandPreprocessor.IsInteractive("git status"));
Check("Get-ChildItem 不是交互式", !CommandPreprocessor.IsInteractive("Get-ChildItem"));

// ─────────────────────────────────────────────────────────────
// ErrorClassifier：把报错归类并给出人话解释
// ─────────────────────────────────────────────────────────────
Section("ErrorClassifier");

CheckEqual("cmd 找不到命令",
    CommandErrorKind.CommandNotFound,
    ErrorClassifier.Classify("'gitx' is not recognized as an internal or external command"));
CheckEqual("PowerShell 找不到 cmdlet",
    CommandErrorKind.CommandNotFound,
    ErrorClassifier.Classify("The term 'foo' is not recognized as the name of a cmdlet"));
CheckEqual("中文找不到命令",
    CommandErrorKind.CommandNotFound,
    ErrorClassifier.Classify("无法将“foo”项识别为 cmdlet、函数或可运行程序的名称"));
CheckEqual("拒绝访问", CommandErrorKind.PermissionDenied,
    ErrorClassifier.Classify("Access is denied."));
CheckEqual("需要管理员权限优先于泛化权限错误", CommandErrorKind.NeedsAdmin,
    ErrorClassifier.Classify("This operation requires elevation."));
CheckEqual("路径不存在", CommandErrorKind.FileNotFound,
    ErrorClassifier.Classify("Cannot find path 'C:\\nope' because it does not exist."));
CheckEqual("网络问题", CommandErrorKind.Network,
    ErrorClassifier.Classify("ssh: Could not resolve host: github.com"));
CheckEqual("磁盘已满", CommandErrorKind.Disk,
    ErrorClassifier.Classify("There is not enough space on the disk."));
CheckEqual("语法错误", CommandErrorKind.Syntax,
    ErrorClassifier.Classify("ParserError: Unexpected token '}' in expression"));
CheckEqual("无关文本不分类", CommandErrorKind.None,
    ErrorClassifier.Classify("everything is fine"));

CheckEqual("提取英文命令名", "gitx",
    ErrorClassifier.ExtractCommandName("'gitx' is not recognized as an internal or external command"));
CheckEqual("提取 cmdlet 命令名", "foo",
    ErrorClassifier.ExtractCommandName("The term 'foo' is not recognized as the name of a cmdlet"));
CheckEqual("提取中文命令名", "foo",
    ErrorClassifier.ExtractCommandName("无法将“foo”项识别为 cmdlet"));
CheckEqual("提取不到时给出占位", "(?)",
    ErrorClassifier.ExtractCommandName("nothing to see here"));

Check("TTY 错误可识别", ErrorClassifier.IsTTYError("error: not a terminal"));
Check("普通文本不是 TTY 错误", !ErrorClassifier.IsTTYError("hello world"));
Check("ANSI 颜色不影响分类",
    CommandErrorKind.CommandNotFound == ErrorClassifier.Classify("\u001b[31m'gitx' is not recognized\u001b[0m"));

// Explain 依赖本地化词条；只要词条存在就应当是"非 key 的句子"
Localization.Current = AppLanguage.SimplifiedChinese;
var explanation = ErrorClassifier.Explain("'gitx' is not recognized as an internal or external command");
Check("失败解释非空", !string.IsNullOrWhiteSpace(explanation), explanation);
Check("失败解释里带命令名", explanation.Contains("gitx"), explanation);
CheckEqual("无匹配时不追加解释", string.Empty, ErrorClassifier.Explain("all good"));

// ─────────────────────────────────────────────────────────────
// 汇总
// ─────────────────────────────────────────────────────────────
Console.WriteLine();
Console.WriteLine(new string('─', 50));
Console.WriteLine($"通过 {passed}，失败 {failed}");
return failed == 0 ? 0 : 1;

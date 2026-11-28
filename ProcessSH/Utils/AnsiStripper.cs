using System.Text;

namespace ProcessSH.Utils;

/// <summary>
/// 去掉 ANSI SGR 转义序列。
/// 单独成一个**纯字符串**工具类（不引用任何 WinUI 类型），
/// 这样可以脱离 UI 直接被单元测试覆盖，也方便 ErrorClassifier 这类纯逻辑复用。
/// </summary>
public static class AnsiStripper
{
    public static string Strip(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;

        var builder = new StringBuilder(input.Length);
        var i = 0;

        while (i < input.Length)
        {
            if (input[i] == '\u001B' && i + 1 < input.Length && input[i + 1] == '[')
            {
                var j = i + 2;
                var found = false;

                while (j < input.Length)
                {
                    var c = input[j];
                    if (c == 'm') { found = true; break; }
                    if (char.IsDigit(c) || c == ';') j++;
                    else break;
                }

                if (found)
                {
                    i = j + 1;
                    continue;
                }
            }

            builder.Append(input[i]);
            i++;
        }

        return builder.ToString();
    }
}

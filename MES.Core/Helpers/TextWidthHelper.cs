namespace MES.Core.Helpers;

/// <summary>
/// 全角字符 → 半角归一（录入容错，用于工单号等纯 ASCII 标识字段）。
/// <para>
/// 全角 ASCII 区 <c>U+FF01–U+FF5E</c> 映射到 <c>U+0021–U+007E</c>（如 <c>：</c>→<c>:</c>、<c>＃</c>→<c>#</c>、<c>～</c>→<c>~</c>），
/// 全角空格 <c>U+3000</c> 映射为半角空格；其余字符原样保留。
/// </para>
/// </summary>
public static class TextWidthHelper
{
    private const int FullWidthOffset = 0xFEE0;

    public static string? ToHalfWidth(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;

        char[]? chars = null;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            char mapped;
            if (c == '\u3000')
                mapped = ' ';
            else if (c >= '\uFF01' && c <= '\uFF5E')
                mapped = (char)(c - FullWidthOffset);
            else
                continue;

            chars ??= value.ToCharArray();
            chars[i] = mapped;
        }

        return chars == null ? value : new string(chars);
    }
}

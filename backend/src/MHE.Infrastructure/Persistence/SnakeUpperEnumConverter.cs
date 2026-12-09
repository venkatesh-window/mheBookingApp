using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace MHE.Infrastructure.Persistence;

public sealed class SnakeUpperEnumConverter<TEnum> : ValueConverter<TEnum, string>
    where TEnum : struct, Enum
{
    public SnakeUpperEnumConverter()
        : base(v => ToSnakeUpper(v.ToString()), s => ParseSnakeUpper(s))
    {
    }

    public static string ToSnakeUpper(string pascal)
    {
        if (string.IsNullOrEmpty(pascal)) return string.Empty;
        var sb = new StringBuilder(pascal.Length + 6);
        for (var i = 0; i < pascal.Length; i++)
        {
            var ch = pascal[i];
            if (i > 0 && char.IsUpper(ch) && !char.IsUpper(pascal[i - 1]))
                sb.Append('_');
            sb.Append(char.ToUpperInvariant(ch));
        }
        return sb.ToString();
    }

    public static TEnum ParseSnakeUpper(string raw)
    {
        var compact = raw.Replace("_", string.Empty, StringComparison.Ordinal);
        return Enum.Parse<TEnum>(compact, ignoreCase: true);
    }
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Yuzuriha.Collect;

/// <summary>
/// Bun 版 (JavaScript) と同じ結果にするための、JavaScript の決まりの写し。
/// .NET の <c>\s</c>・<c>\d</c>・<c>Trim()</c>・<c>double.Parse</c> は JavaScript と範囲が少し違うので、使うところはこれを通す
/// </summary>
public static partial class Js
{
    /// <summary>JavaScript の <c>\s</c> (WhiteSpace と LineTerminator)。.NET の <c>\s</c> は U+0085 を含み U+FEFF を含まない</summary>
    public const string Space = @"[\t\n\v\f\r \u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000\ufeff]";

    static readonly char[] SpaceChars =
        "\t\n\v\f\r \u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000\ufeff".ToCharArray();

    /// <summary><c>String.prototype.trim</c></summary>
    public static string Trim(string text) => text.Trim(SpaceChars);

    /// <summary><c>text.replace(/\s+/g, replacement)</c></summary>
    public static string CollapseSpace(string text, string replacement) => Spaces().Replace(text, replacement);

    /// <summary><c>Number(text)</c> (文字列から)。読めなければ NaN、空白だけなら 0</summary>
    public static double Number(string text)
    {
        var t = Trim(text);
        if (t.Length == 0) return 0;
        switch (t)
        {
            case "Infinity" or "+Infinity": return double.PositiveInfinity;
            case "-Infinity": return double.NegativeInfinity;
        }
        if (t.Length > 2 && t[0] == '0' && (t[1] | 0x20) is 'x' or 'o' or 'b')
        {
            var radix = (t[1] | 0x20) switch { 'x' => 16, 'o' => 8, _ => 2 };
            double value = 0;
            foreach (var c in t.AsSpan(2))
            {
                var digit = c switch
                {
                    >= '0' and <= '9' => c - '0',
                    >= 'a' and <= 'z' => c - 'a' + 10,
                    >= 'A' and <= 'Z' => c - 'A' + 10,
                    _ => 99,
                };
                if (digit >= radix) return double.NaN;
                value = value * radix + digit;
            }
            return value;
        }
        return Decimal().IsMatch(t) ? double.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture) : double.NaN;
    }

    /// <summary><c>Math.round</c> (.5 は大きい方へ)</summary>
    public static double Round(double value) => Math.Floor(value + 0.5);

    /// <summary><c>encodeURIComponent</c>。.NET の <c>Uri.EscapeDataString</c> は <c>!*'()</c> も逃がすので使わない</summary>
    public static string EncodeUriComponent(string text)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            var c = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || "-_.!~*'()".Contains(c))) sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary><c>decodeURIComponent</c>。崩れた <c>%</c> と UTF-8 は JavaScript と同じく例外にする</summary>
    public static string DecodeUriComponent(string text)
    {
        if (!text.Contains('%')) return text;
        var bytes = new List<byte>();
        var sb = new StringBuilder();
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        void Flush()
        {
            if (bytes.Count == 0) return;
            try { sb.Append(strict.GetString([.. bytes])); }
            catch (DecoderFallbackException e) { throw new FormatException("URI malformed", e); }
            bytes.Clear();
        }
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%')
            {
                if (i + 2 >= text.Length || !byte.TryParse(text.AsSpan(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var b))
                    throw new FormatException("URI malformed");
                bytes.Add(b);
                i += 2;
            }
            else
            {
                Flush();
                sb.Append(text[i]);
            }
        }
        Flush();
        return sb.ToString();
    }

    /// <summary>
    /// Node の <c>Buffer.from(text, "base64")</c>。base64 と base64url のどちらも読み、字でないものは飛ばし、
    /// <c>=</c> で止まる。端の 1 字は捨てる (例外にしない)
    /// </summary>
    public static byte[] Base64Loose(string text)
    {
        var output = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in text)
        {
            int v = c switch
            {
                >= 'A' and <= 'Z' => c - 'A',
                >= 'a' and <= 'z' => c - 'a' + 26,
                >= '0' and <= '9' => c - '0' + 52,
                '+' or '-' => 62,
                '/' or '_' => 63,
                '=' => -2,
                _ => -1,
            };
            if (v == -2) break;
            if (v < 0) continue;
            buffer = (buffer << 6) | v;
            bits += 6;
            if (bits >= 8)
            {
                bits -= 8;
                output.Add((byte)(buffer >> bits));
                buffer &= (1 << bits) - 1;
            }
        }
        return [.. output];
    }

    /// <summary><c>new Date(text).toISOString()</c> の形 (UTC、ミリ秒 3 桁、Z)</summary>
    public static string IsoString(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    [GeneratedRegex(Space + "+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^[+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$")]
    private static partial Regex Decimal();
}

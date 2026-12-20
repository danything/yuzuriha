using System.Globalization;
using System.Text.RegularExpressions;

namespace Yuzuriha.Collect;

/// <summary>日本語の住所・価格・日付の読み方 (取得元に共通。Bun 版の sources/common.ts と geocode.ts)</summary>
public static partial class Text
{
    public readonly record struct Address(string Prefecture, string City, string Rest);

    /// <summary>「山形県尾花沢市大字延沢」を都道府県・市区町村・それ以降に割る</summary>
    public static Address SplitAddress(string text)
    {
        var cleaned = Js.CollapseSpace(text, "");
        cleaned = Note().Replace(cleaned, "");
        var pref = Prefecture().Match(cleaned);
        if (!pref.Success) return new("", "", cleaned);
        var prefecture = pref.Groups[1].Value;
        var after = cleaned[(cleaned.IndexOf(prefecture, StringComparison.Ordinal) + prefecture.Length)..];
        // 郡がある場合は郡＋町村までを市区町村として扱う
        var city = City().Match(after);
        return city.Success
            ? new(prefecture, city.Groups[1].Value, after[city.Groups[1].Length..])
            : new(prefecture, "", after);
    }

    /// <summary>「０円」「50万円」「1.2億円」を円に直す。読めなければ <paramref name="fallback"/></summary>
    public static double ParsePrice(string? text, double fallback = double.NaN)
    {
        var half = FullWidthDigit().Replace(text ?? "", m => ((char)(m.Value[0] - 0xfee0)).ToString());
        var match = Price().Match(half);
        if (!match.Success) return fallback;
        var value = Js.Number(match.Groups[1].Value.Replace(",", "", StringComparison.Ordinal));
        if (!double.IsFinite(value)) return fallback;
        var unit = match.Groups[2].Value;
        return Js.Round(value * (unit == "億" ? 1e8 : unit == "万" ? 1e4 : 1));
    }

    /// <summary>掲載日は JST で timezone が付いていないので、明示して ISO (UTC) に直す</summary>
    public static string JstToIso(string text)
    {
        var at = text.IndexOf(' ', StringComparison.Ordinal);
        var stamp = at < 0 ? text : string.Concat(text.AsSpan(0, at), "T", text.AsSpan(at + 1));
        var full = stamp.Contains('T', StringComparison.Ordinal) ? $"{stamp}+09:00" : $"{stamp}T00:00:00+09:00";
        // Date が読めない値は Bun 版では toISOString が投げて止まる。同じく止める
        if (!DateTimeOffset.TryParse(full, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new FormatException($"日付を読めません: {text}");
        return Js.IsoString(time);
    }

    /// <summary>null や空文字は NaN (<c>Number()</c> に渡すと 0 になってしまうので明示的に弾く)</summary>
    public static double ToNumber(string? value) =>
        value is null || Js.Trim(value).Length == 0 ? double.NaN : Js.Number(value);

    /// <summary>
    /// 掲載住所は表記がまちまちなので、検索に通る形に均す。
    /// 「①…②…」の複数筆は先頭だけ、括弧の注記と 2 筆目以降は落とす
    /// </summary>
    public static string NormalizeAddress(string prefecture, string city, string? address)
    {
        var a = Js.Trim(Newline().Replace(address ?? "", " "));
        a = CircledNumber().Split(a).FirstOrDefault(s => s.Length > 0) ?? a;
        a = Bracketed().Replace(a, " ");
        a = Comma().Split(a)[0];
        a = Js.Trim(a);
        // 住所欄に都道府県から入っていることがあるので、二重に前置しない
        var head = a.StartsWith(prefecture, StringComparison.Ordinal)
            ? ""
            : $"{prefecture}{(a.StartsWith(city, StringComparison.Ordinal) ? "" : city)}";
        return Js.CollapseSpace($"{head}{a}", "");
    }

    [GeneratedRegex("※.*$")]
    private static partial Regex Note();

    [GeneratedRegex("(北海道|東京都|京都府|大阪府|(?:青森|岩手|宮城|秋田|山形|福島|茨城|栃木|群馬|埼玉|千葉|神奈川|新潟|富山|石川|福井|山梨|長野|岐阜|静岡|愛知|三重|滋賀|兵庫|奈良|和歌山|鳥取|島根|岡山|広島|山口|徳島|香川|愛媛|高知|福岡|佐賀|長崎|熊本|大分|宮崎|鹿児島|沖縄)県)")]
    private static partial Regex Prefecture();

    [GeneratedRegex("^(.+?郡.+?[町村]|.+?[市区町村])")]
    private static partial Regex City();

    [GeneratedRegex("[０-９]")]
    private static partial Regex FullWidthDigit();

    [GeneratedRegex("([0-9.,]+)" + Js.Space + "*(億|万)?円")]
    private static partial Regex Price();

    [GeneratedRegex("\r?\n")]
    private static partial Regex Newline();

    [GeneratedRegex("[①②③④⑤⑥⑦⑧⑨⑩]")]
    private static partial Regex CircledNumber();

    [GeneratedRegex("[（(【「][^）)】」]*[）)】」]")]
    private static partial Regex Bracketed();

    [GeneratedRegex("[,、]")]
    private static partial Regex Comma();
}

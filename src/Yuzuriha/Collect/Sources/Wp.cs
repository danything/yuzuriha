using System.Text.Json;

namespace Yuzuriha.Collect.Sources;

/// <summary>WordPress の投稿 (負動産の掲示板と NISUMEL がどちらもこの形)</summary>
static class Wp
{
    public static string Title(JsonElement post) => post.Str("title", "rendered") ?? "";

    public static string Content(JsonElement post) => post.Str("content", "rendered") ?? "";

    /// <summary>
    /// アイキャッチ。PDF など画像以外のファイルを設定している投稿がある。その場合でも WordPress が生成する
    /// 画像プレビュー (medium サイズ) があればそれを使う
    /// </summary>
    public static string? Image(JsonElement post)
    {
        if (post.At("_embedded", "wp:featuredmedia") is not { ValueKind: JsonValueKind.Array } list || list.GetArrayLength() == 0) return null;
        var media = list[0];
        if (media.ValueKind != JsonValueKind.Object) return null;
        if (media.Str("mime_type")?.StartsWith("image/", StringComparison.Ordinal) == true) return media.Str("source_url");
        return media.Str("media_details", "sizes", "medium", "mime_type")?.StartsWith("image/", StringComparison.Ordinal) == true
            ? media.Str("media_details", "sizes", "medium", "source_url")
            : null;
    }
}

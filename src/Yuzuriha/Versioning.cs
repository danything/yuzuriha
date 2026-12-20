using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Yuzuriha;

/// <summary>
/// assets/ の URL に中身の版を付ける。
///
/// assets/ のファイル名は固定 (main.js・styles.css など) なので、同じ URL のまま中身が替わる。
/// 以前は 1 時間キャッシュさせていて、Cloudflare とブラウザに古い main.js が残り、デプロイしても
/// 新しいページに古いコードが組み合わさった (2026-11-16)。
///
/// そこで、ページの中の <c>./assets/…</c> に <c>?v=&lt;中身のハッシュ&gt;</c> を足す。中身が替われば URL も替わるので、
/// 版の付いた URL は長くキャッシュさせてよい。版の無い URL (maplibre が自分で読む worker の chunk、
/// main.js が読む assets/gsi/ の注記とスプライト) と、古い版の URL は毎回問い合わせさせる。
/// </summary>
public static partial class Versioning
{
    /// <summary>版の付いた URL。中身が替われば URL も替わるので、取り直させることは無い</summary>
    public const string Immutable = "public, max-age=31536000, immutable";

    /// <summary>版の無い URL と古い版の URL。持っていてよいが、使う前に毎回問い合わせる (変わっていなければ 304)</summary>
    public const string Revalidate = "public, max-age=0, must-revalidate";

    /// <summary>中身から作る版。URL と ETag に使う (SHA-256 の base64url の頭 16 字。Bun 版と同じ値)</summary>
    public static string Digest(ReadOnlySpan<byte> bytes) =>
        Base64Url.EncodeToString(SHA256.HashData(bytes))[..16];

    /// <summary>
    /// HTML の中の <c>"./assets/&lt;名前&gt;"</c> (引用符で囲んだもの) に <c>?v=&lt;版&gt;</c> を足す。
    /// importmap の JSON も同じ形なので一緒に替わる。<paramref name="versionOf"/> が版を返さない名前 (配っていないもの) は触らない
    /// </summary>
    public static string StampAssetUrls(string html, Func<string, string?> versionOf) =>
        AssetUrl().Replace(html, m =>
        {
            var (quote, name) = (m.Groups[1].Value, m.Groups[2].Value);
            return versionOf(name) is { } version ? $"{quote}./assets/{name}?v={version}{quote}" : m.Value;
        });

    /// <summary>要求の <c>?v=</c> が今の中身の版と合うときだけ長くキャッシュさせる</summary>
    public static string AssetCacheControl(string? requested, string current) =>
        requested == current ? Immutable : Revalidate;

    [GeneratedRegex("""(["'])\./assets/([^"'?#\s]+)\1""")]
    private static partial Regex AssetUrl();
}

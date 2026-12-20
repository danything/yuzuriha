using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using RazorSlices;

namespace Yuzuriha;

/// <summary>
/// 画面のファイル (wwwroot)。実行ファイルに埋め込んで配る (イメージは実行ファイル 1 つ)。
/// 中身は変わらないので、版とページは起動時に 1 度だけ作る
/// </summary>
public static class Assets
{
    const string Prefix = "wwwroot/";

    /// <summary>assets/ の中の名前 (<c>gsi/anno.json</c> など) → 中身</summary>
    public static Dictionary<string, Resource> Load()
    {
        var assembly = typeof(Assets).Assembly;
        var assets = new Dictionary<string, Resource>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            // Windows で組むと下のフォルダの区切りが \ になる
            var name = resource.Replace('\\', '/');
            if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            name = name[Prefix.Length..];
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            assets[name] = new Resource(bytes.ToArray(), Resource.TypeOf(name));
        }
        return assets;
    }

    /// <summary>地図のページ。assets/ の URL に今の中身の版を付けて書く</summary>
    public static async Task<Resource> Page(IReadOnlyDictionary<string, Resource> assets)
    {
        var slice = Slices.Index.Create(name => $"./assets/{name}?v={assets[name].Version}");
        var sb = new StringBuilder();
        // 既定の HtmlEncoder は ASCII の外を全部 &#x..; にする。日本語はそのまま出す (< > & " は変わらず逃がす)
        await slice.RenderAsync(sb, HtmlEncoder.Create(UnicodeRanges.All));
        return Resource.Text(sb.ToString(), "text/html;charset=utf-8");
    }
}

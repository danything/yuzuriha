using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Yuzuriha.Collect;

/// <summary>
/// 取得元の HTML を読む (AngleSharp)。Bun 版は正規表現でタグを落としていたが、ここではブラウザと同じ形に組んでから字を拾う。
/// 実体参照はすべて戻る (Bun 版は &amp;nbsp; など 8 つだけ戻していた)
/// </summary>
public static class Html
{
    static readonly HtmlParser Parser = new();

    public static IDocument Parse(string html) => Parser.ParseDocument(html);

    /// <summary>タグを落として実体参照を戻す。<paramref name="keepBreaks"/> を立てると改行を残す (行ごとに読みたい本文用)</summary>
    public static string StripTags(string? html, bool keepBreaks = false) =>
        Finish(Collect(Parse(html ?? "").DocumentElement), keepBreaks);

    /// <summary>要素の字 (<c>&lt;br&gt;</c> は改行)。整え方は <see cref="StripTags"/> と同じ</summary>
    public static string TextOf(INode node, bool keepBreaks = false) => Finish(Collect(node), keepBreaks);

    /// <summary>
    /// 要素の頭の字 (最初の子要素・コメントの手前まで)。Bun 版の <c>class名[^&gt;]*&gt;([^&lt;]+)</c> にあたる。
    /// 子要素が後ろに続く要素 (<c>&lt;div&gt;所在地 &lt;div&gt;価格&lt;/div&gt;&lt;/div&gt;</c>) から前の字だけを取る
    /// </summary>
    public static string LeadText(IElement element)
    {
        var sb = new StringBuilder();
        foreach (var child in element.ChildNodes)
        {
            if (child is not IText text) break;
            sb.Append(text.Data);
        }
        return sb.ToString();
    }

    /// <summary>字のノードだけの要素なら、その字。子要素やコメントがあれば null (Bun 版の <c>&lt;h3[^&gt;]*&gt;([^&lt;]+)&lt;/h3&gt;</c>)</summary>
    public static string? PlainText(IElement element)
    {
        if (element.ChildNodes.Length == 0 || element.ChildNodes.Any(n => n is not IText)) return null;
        return element.TextContent;
    }

    /// <summary>
    /// 見出し (h2) ごとに、その見出しから次の見出しまでの字。文書の順に読むので、入れ子の深さは問わない
    /// (Bun 版の <c>&lt;h2…&gt;(…)&lt;/h2&gt;(…)(?=&lt;h2|$)</c>)
    /// </summary>
    public static List<(string Heading, string Body)> Sections(IDocument document, string heading, bool keepBreaks)
    {
        var sections = new List<(string, StringBuilder)>();
        void Walk(INode node)
        {
            foreach (var child in node.ChildNodes)
            {
                if (child is IElement e && e.LocalName == heading)
                {
                    sections.Add((TextOf(e), new StringBuilder()));
                    continue;
                }
                if (sections.Count == 0)
                {
                    Walk(child);
                    continue;
                }
                var body = sections[^1].Item2;
                switch (child)
                {
                    case IText t: body.Append(t.Data); break;
                    case IElement { LocalName: "br" }: body.Append('\n'); break;
                    case IElement: Walk(child); break;
                }
            }
        }
        Walk(document.DocumentElement);
        return [.. sections.Select(s => (s.Item1, Finish(s.Item2.ToString(), keepBreaks)))];
    }

    /// <summary>もう字になったもの (実体参照を戻した後) を <see cref="StripTags"/> と同じく整える</summary>
    public static string Clean(string text) => Finish(text, keepBreaks: false);

    static string Collect(INode node)
    {
        var sb = new StringBuilder();
        void Walk(INode n)
        {
            foreach (var child in n.ChildNodes)
            {
                switch (child)
                {
                    case IText t: sb.Append(t.Data); break;
                    case IElement { LocalName: "br" }: sb.Append('\n'); break;
                    case IElement: Walk(child); break;
                }
            }
        }
        Walk(node);
        return sb.ToString();
    }

    /// <summary>
    /// 改行しない空白 (U+00A0) は空白にする (Bun 版は &amp;nbsp; を空白に戻していた)。
    /// <paramref name="keepBreaks"/> が無ければ空白をまとめて 1 つにし、両端を落とす
    /// </summary>
    static string Finish(string text, bool keepBreaks)
    {
        text = text.Replace('\u00a0', ' ');
        return Js.Trim(keepBreaks ? text : Js.CollapseSpace(text, " "));
    }
}

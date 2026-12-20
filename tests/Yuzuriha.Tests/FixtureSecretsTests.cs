using System.Text.RegularExpressions;

namespace Yuzuriha.Tests;

/// <summary>
/// 取得元のページをそのまま fixture にすると、先方の API キーなどが入ることがある (家いちばの Google API キー)。
/// fixture を足すときはキーの形を伏せる (例: REDACTED_GOOGLE_API_KEY)。ここで入っていないことを確かめる
/// </summary>
[TestClass]
public sealed partial class FixtureSecretsTests
{
    [TestMethod]
    public void fixtureにキーやトークンの形が無い()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var found = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => SecretLike().IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(dir, f))
            .ToList();
        Assert.IsEmpty(found, $"キーの形が入っている (値は伏せて置き換える): {string.Join(", ", found)}");
    }

    [GeneratedRegex(@"AIza[0-9A-Za-z_-]{30,}|gh[opsur]_[0-9A-Za-z]{30,}|xox[abprs]-[0-9A-Za-z-]{10,}|eyJ[0-9A-Za-z_-]{10,}\.eyJ[0-9A-Za-z_-]{10,}|AKIA[0-9A-Z]{16}|-----BEGIN [A-Z ]*PRIVATE KEY")]
    private static partial Regex SecretLike();
}

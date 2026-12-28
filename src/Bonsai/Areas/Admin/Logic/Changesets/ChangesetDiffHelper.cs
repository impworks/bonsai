using System.Net;
using System.Text.RegularExpressions;

namespace Bonsai.Areas.Admin.Logic.Changesets;

/// <summary>
/// Compares rendered HTML values word by word.
/// </summary>
public static class ChangesetDiffHelper
{
    /// <summary>
    /// Numeric HTML entity: Razor encodes every non-Latin letter like this.
    /// </summary>
    private static readonly Regex NumericEntityRegex = new Regex(@"&#(x[0-9a-f]+|[0-9]+);", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Text consisting only of word characters.
    /// </summary>
    private static readonly Regex WordOnlyRegex = new Regex(@"^[\p{L}\p{M}\p{N}]+$", RegexOptions.Compiled);

    /// <summary>
    /// Word in any language, except for the contents of tags and entities.
    /// The lookbehinds are bounded to avoid quadratic time on long texts.
    /// </summary>
    private static readonly Regex WordRegex = new Regex(@"(?<!<[^<>]{0,1000})(?<!&[^\s;&<>]{0,10})[\p{L}\p{M}\p{N}_]+", RegexOptions.Compiled);

    /// <summary>
    /// Returns the HTML with differences marked by "ins" and "del" tags.
    /// </summary>
    public static string GetDiff(string oldHtml, string newHtml)
    {
        var diff = new HtmlDiff.HtmlDiff(DecodeLetters(oldHtml), DecodeLetters(newHtml));

        // by default, only Latin words are compared as a whole, others are split into letters
        diff.AddBlockExpression(WordRegex);

        return diff.Build();
    }

    /// <summary>
    /// Replaces encoded letters and digits with actual characters.
    /// Everything else is kept encoded, so the markup is not affected.
    /// </summary>
    private static string DecodeLetters(string html)
    {
        return NumericEntityRegex.Replace(html ?? "", m =>
        {
            var decoded = WebUtility.HtmlDecode(m.Value);
            return WordOnlyRegex.IsMatch(decoded) ? decoded : m.Value;
        });
    }
}

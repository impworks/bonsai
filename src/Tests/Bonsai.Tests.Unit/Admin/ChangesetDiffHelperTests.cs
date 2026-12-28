using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Bonsai.Areas.Admin.Logic.Changesets;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// Word-by-word comparison of rendered changeset values.
/// </summary>
public class ChangesetDiffHelperTests
{
    [Theory]
    [InlineData("7 апреля 1974", "7 марта 1974", "апреля", "марта")]
    [InlineData("7 April 1974", "7 March 1974", "April", "March")]
    [InlineData("Исходный текст страницы.", "Изменённый текст страницы.", "Исходный", "Изменённый")]
    public void Words_are_replaced_as_a_whole(string oldText, string newText, string deleted, string inserted)
    {
        AssertSingleReplacement(ChangesetDiffHelper.GetDiff(oldText, newText), deleted, inserted);
    }

    [Fact]
    public void Words_encoded_by_Razor_are_replaced_as_a_whole()
    {
        var diff = ChangesetDiffHelper.GetDiff(Render("7 апреля 1974"), Render("7 марта 1974"));

        AssertSingleReplacement(diff, "апреля", "марта");
        Assert.StartsWith("<li><span>Дата: 7", diff);
        Assert.EndsWith(" 1974</span></li>", diff);

        static string Render(string date) => $"<li><span>{HtmlEncoder.Default.Encode("Дата: " + date)}</span></li>";
    }

    [Fact]
    public void Entities_are_not_split_or_decoded()
    {
        var diff = ChangesetDiffHelper.GetDiff("&#60;b&#x3E; &quot;Имя&quot; &amp;", "&#60;b&#x3E; &quot;Фамилия&quot; &lt;");

        Assert.StartsWith("&#60;b&#x3E; &quot;<del class='diffmod'>Имя</del><ins class='diffmod'>Фамилия</ins>&quot;", diff);
        Assert.Contains("<del class='diffmod'>&amp;</del><ins class='diffmod'>&lt;</ins>", diff.Replace("> &", ">&"));
    }

    [Fact]
    public void Tags_are_not_split()
    {
        var diff = ChangesetDiffHelper.GetDiff("<a href=\"/стр/один\">Да</a>", "<a href=\"/стр/два\">Да</a>");

        var withoutTags = Regex.Replace(diff, "<[^<>]*>", "");
        Assert.DoesNotContain("<", withoutTags);
        Assert.DoesNotContain("href", withoutTags);
    }

    [Fact]
    public void Missing_values_are_treated_as_empty()
    {
        Assert.Equal("<ins class='diffins'>Новый текст</ins>", ChangesetDiffHelper.GetDiff(null, "Новый текст"));
        Assert.Equal("<del class='diffdel'>Старый текст</del>", ChangesetDiffHelper.GetDiff("Старый текст", null));
    }

    private static void AssertSingleReplacement(string diff, string deleted, string inserted)
    {
        var del = Assert.Single(Regex.Matches(diff, "<del[^>]*>(.*?)</del>"));
        var ins = Assert.Single(Regex.Matches(diff, "<ins[^>]*>(.*?)</ins>"));
        Assert.Equal(deleted, del.Groups[1].Value.Trim());
        Assert.Equal(inserted, ins.Groups[1].Value.Trim());
    }
}

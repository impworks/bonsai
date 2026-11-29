using Bonsai.Code.DomainModel.Media;
using Bonsai.Code.Utils.Helpers;
using Bonsai.Data.Models;

namespace Bonsai.Tests.Unit.Utils;

/// <summary>
/// Page keys, normalized titles and media keys.
/// </summary>
public class PageHelperTests
{
    [Theory]
    [InlineData("Иванов Иван Петрович", "Иванов_Иван_Петрович")]
    [InlineData("Ёжик в тумане", "Ёжик_в_тумане")]
    [InlineData("John Smith", "John_Smith")]
    [InlineData("Smith, John-Paul", "Smith,_John-Paul")]
    [InlineData("Hello, World!", "Hello,_World_")]
    [InlineData("a/b?c#d", "a_b_c_d")]
    [InlineData("Отпуск 2015", "Отпуск_2015")]
    [InlineData("already_encoded", "already_encoded")]
    public void EncodeTitle_replaces_everything_but_letters_digits_comma_and_dash(string title, string expected)
    {
        Assert.Equal(expected, PageHelper.EncodeTitle(title));
    }

    [Fact]
    public void EncodeTitle_keeps_the_length()
    {
        const string title = "Свадьба Ивана Иванова и Анны Семеновой";
        Assert.Equal(title.Length, PageHelper.EncodeTitle(title).Length);
    }

    [Theory]
    [InlineData("Иванов ИВАН Петрович", "иванов иван петрович")]
    [InlineData("ЁЛКА", "ёлка")]
    [InlineData("John SMITH", "john smith")]
    [InlineData(null, null)]
    public void NormalizeTitle_lowercases_with_locale_culture(string title, string expected)
    {
        Assert.Equal(expected, PageHelper.NormalizeTitle(title));
    }

    [Fact]
    public void GetMediaKey_matches_the_key_used_in_the_seed_description()
    {
        // SampleDescription.md references this photo of the seed data by its media key
        var id = Guid.Parse("1c40e722-3ce7-49e0-90dd-8c83a6753c0f");

        Assert.Equal("IudAHOc84EmQ3YyDpnU8Dw", PageHelper.GetMediaKey(id));
    }

    [Fact]
    public void GetMediaKey_is_url_safe_and_round_trips()
    {
        for (var i = 0; i < 200; i++)
        {
            var id = Guid.NewGuid();
            var key = PageHelper.GetMediaKey(id);

            Assert.Equal(22, key.Length);
            Assert.DoesNotContain('+', key);
            Assert.DoesNotContain('/', key);
            Assert.DoesNotContain('=', key);
            Assert.Equal(id, PageHelper.GetMediaId(key));
        }
    }

    [Theory]
    [InlineData(null, null, null, null, "~/assets/img/unknown-person.svg")]
    [InlineData(PageType.Pet, null, null, null, "~/assets/img/unknown-pet.svg")]
    [InlineData(PageType.Location, "", null, null, "~/assets/img/unknown-location.svg")]
    [InlineData(PageType.Person, null, "~/fallback.png", null, "~/fallback.png")]
    [InlineData(PageType.Person, "~/media/a.jpg", "~/fallback.png", null, "~/media/a.jpg")]
    [InlineData(PageType.Person, "~/media/a.jpg", null, MediaSize.Small, "~/media/a.sm.jpg")]
    [InlineData(PageType.Person, "~/media/a.jpg", null, MediaSize.Medium, "~/media/a.md.jpg")]
    [InlineData(PageType.Person, "~/media/a.jpg", null, MediaSize.Large, "~/media/a.lg.jpg")]
    [InlineData(PageType.Person, "~/media/a.jpg", null, MediaSize.Original, "~/media/a.jpg")]
    public void GetPageImageUrl(PageType? type, string image, string fallback, MediaSize? size, string expected)
    {
        Assert.Equal(expected, PageHelper.GetPageImageUrl(type, image, fallback, size));
    }
}

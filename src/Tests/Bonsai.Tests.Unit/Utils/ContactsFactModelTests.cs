using Bonsai.Code.DomainModel.Facts.Models;
using Bonsai.Code.Utils.Validation;

namespace Bonsai.Tests.Unit.Utils;

/// <summary>
/// Contact links are written to the href attribute: only https, mailto and tel links are allowed.
/// </summary>
public class ContactsFactModelTests
{
    [Theory]
    [InlineData(ContactType.Telegram, "@some_user", "https://t.me/some_user")]
    [InlineData(ContactType.Telegram, "https://t.me/some_user", "https://t.me/some_user")]
    [InlineData(ContactType.Twitter, "@Some-User", "https://twitter.com/Some-User")]
    [InlineData(ContactType.Twitter, "https://twitter.com/some_user", "https://twitter.com/some_user")]
    [InlineData(ContactType.Facebook, "https://facebook.com/some.user", "https://facebook.com/some.user")]
    [InlineData(ContactType.Email, "a@example.com", "mailto:a@example.com")]
    [InlineData(ContactType.Phone, "+123456", "tel:+123456")]
    public void GetLink_returns_the_link_for_valid_values(ContactType type, string value, string expected)
    {
        Assert.Equal(expected, new ContactFactItem { Type = type, Value = value }.GetLink());
    }

    [Theory]
    [InlineData(ContactType.Telegram, "javascript:alert(1)//@a")]
    [InlineData(ContactType.Twitter, "javascript:alert('@a')")]
    [InlineData(ContactType.Facebook, "javascript:alert(1)")]
    [InlineData(ContactType.Github, "data:text/html,x")]
    [InlineData(ContactType.Youtube, "")]
    [InlineData(ContactType.Youtube, null)]
    public void GetLink_returns_null_for_values_with_other_schemes(ContactType type, string value)
    {
        Assert.Null(new ContactFactItem { Type = type, Value = value }.GetLink());
    }

    [Fact]
    public void GetLink_escapes_the_handle()
    {
        var link = new ContactFactItem { Type = ContactType.Telegram, Value = "@a\" onclick=\"alert(1)" }.GetLink();

        Assert.StartsWith("https://t.me/a", link);
        Assert.DoesNotContain("\"", link);
        Assert.DoesNotContain(" ", link);
    }

    [Theory]
    [InlineData(ContactType.Telegram, "@some_user")]
    [InlineData(ContactType.Telegram, "@SomeUser")]
    [InlineData(ContactType.Twitter, "https://twitter.com/some_user")]
    [InlineData(ContactType.Facebook, "https://facebook.com/some.user")]
    [InlineData(ContactType.Email, "a@example.com")]
    [InlineData(ContactType.Phone, "+123456")]
    public void Validate_accepts_valid_values(ContactType type, string value)
    {
        Create(type, value).Validate();
    }

    [Theory]
    [InlineData(ContactType.Telegram, "javascript:alert(1)//@a")]
    [InlineData(ContactType.Twitter, "javascript:alert('@a')")]
    [InlineData(ContactType.Telegram, "@a b")]
    [InlineData(ContactType.Facebook, "javascript:alert(1)")]
    [InlineData(ContactType.Facebook, "http://facebook.com/some.user")]
    public void Validate_rejects_values_that_are_neither_handles_nor_https_links(ContactType type, string value)
    {
        Assert.Throws<ValidationException>(() => Create(type, value).Validate());
    }

    private static ContactsFactModel Create(ContactType type, string value)
    {
        return new ContactsFactModel { Values = [new ContactFactItem { Type = type, Value = value }] };
    }
}

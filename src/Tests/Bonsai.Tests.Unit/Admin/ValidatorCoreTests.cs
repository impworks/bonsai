using Bonsai.Areas.Admin.Logic.Validation;
using Bonsai.Code.Utils.Validation;
using Bonsai.Data.Models;
using Bonsai.Localization;
using Bonsai.Tests.Unit.Helpers;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// Consistency rules of <see cref="ValidatorCore"/> on an in-memory relation context.
/// </summary>
public class ValidatorCoreTests
{
    // U+2014 (em dash) used by the en-US range format; built from its code to keep the source ASCII
    private static readonly string EmDash = ((char) 0x2014).ToString();

    [Fact]
    public async Task Consistent_family_has_no_errors()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var dad = b.Person("Dad", true, "1960.01.01");
        var mom = b.Person("Mom", false, "1962.01.01");
        var kid = b.Person("Kid", true, "1990.01.01");
        b.Relation(kid, RelationType.Parent, dad);
        b.Relation(kid, RelationType.Parent, mom);
        b.Relation(dad, RelationType.Spouse, mom, "1985.01.01-");

        var core = Validate(b, kid, dad, mom);

        Assert.Empty(core.Errors);
        core.ThrowIfInvalid(b.Context, "Prop"); // does not throw
    }

    [Fact]
    public async Task Birth_after_death()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var p = b.Person("Ghost", true, "2000.01.01", "1990.01.01");

        var error = Assert.Single(Validate(b).Errors);
        Assert.Equal(Texts.Admin_Validation_Page_BirthAfterDeath, error.Message);
        Assert.Equal([p], error.PageIds);
    }

    [Fact]
    public async Task Birth_and_death_on_the_same_day_is_allowed()
    {
        var b = await RelationContextBuilder.CreateAsync();
        b.Person("Short life", true, "2000.01.01", "2000.01.01");

        Assert.Empty(Validate(b).Errors);
    }

    [Theory]
    [InlineData("2000.01.01", "1990.01.01")]
    [InlineData("1990.01.01", "1990.01.01")]
    public async Task Parent_must_be_older_than_child(string parentBirth, string childBirth)
    {
        var b = await RelationContextBuilder.CreateAsync();
        var parent = b.Person("Parent", true, parentBirth);
        var child = b.Person("Child", true, childBirth);
        b.Relation(child, RelationType.Parent, parent);

        var error = Assert.Single(Validate(b).Errors);
        Assert.Equal(Texts.Admin_Validation_Page_ParentYoungerThanChild, error.Message);
        Assert.Equal([parent, child], error.PageIds);
    }

    [Fact]
    public async Task Unknown_birth_dates_are_not_compared()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var parent = b.Person("Parent", true);
        var child = b.Person("Child", true, "1990.01.01");
        b.Relation(child, RelationType.Parent, parent);

        Assert.Empty(Validate(b).Errors);
    }

    [Fact]
    public async Task More_than_two_biological_parents()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var kid = b.Person("Kid");
        b.Relation(kid, RelationType.Parent, b.Person("P1", true));
        b.Relation(kid, RelationType.Parent, b.Person("P2", false));
        b.Relation(kid, RelationType.Parent, b.Person("P3", false));

        var error = Assert.Single(Validate(b).Errors);
        Assert.Equal(Texts.Admin_Validation_Page_ManyBioParents, error.Message);
        Assert.Equal([kid], error.PageIds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Biological_parents_of_the_same_gender(bool isMale)
    {
        var b = await RelationContextBuilder.CreateAsync();
        var kid = b.Person("Kid");
        var p1 = b.Person("P1", isMale);
        var p2 = b.Person("P2", isMale);
        b.Relation(kid, RelationType.Parent, p1);
        b.Relation(kid, RelationType.Parent, p2);

        var error = Assert.Single(Validate(b).Errors);
        Assert.Equal(Texts.Admin_Validation_Page_BioParentsSameGender, error.Message);
        Assert.Equal([p1, p2, kid], error.PageIds);
    }

    [Fact]
    public async Task Parents_of_unknown_gender_are_allowed()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var kid = b.Person("Kid");
        b.Relation(kid, RelationType.Parent, b.Person("P1"));
        b.Relation(kid, RelationType.Parent, b.Person("P2"));

        Assert.Empty(Validate(b).Errors);
    }

    [Fact]
    public async Task Step_parents_do_not_count_as_biological_parents()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var kid = b.Person("Kid");
        b.Relation(kid, RelationType.Parent, b.Person("Dad", true));
        b.Relation(kid, RelationType.Parent, b.Person("Mom", false));
        b.Relation(kid, RelationType.StepParent, b.Person("Stepdad", true));

        Assert.Empty(Validate(b).Errors);
    }

    [Fact]
    public async Task Spouse_born_after_the_other_spouse_died()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var first = b.Person("First", true, "1900.01.01", "1950.01.01");
        var second = b.Person("Second", false, "1960.05.05");
        b.Relation(first, RelationType.Spouse, second);

        var error = Assert.Single(Validate(b).Errors);
        Assert.Equal(string.Format(Texts.Admin_Validation_Page_SpouseLifetimesNoOverlap, "May 5, 1960", "January 1, 1950"), error.Message);
        Assert.Equal([first, second], error.PageIds);
    }

    [Fact]
    public async Task Marriage_must_fit_into_both_lifetimes()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var first = b.Person("First", true, "1950.01.01", "1980.01.01");
        var second = b.Person("Second", false, "1955.01.01");
        b.Relation(first, RelationType.Spouse, second, "1975.01.01-1990.01.01");

        var error = Assert.Single(Validate(b).Errors);
        Assert.Equal(string.Format(Texts.Admin_Validation_Page_MarriageExceedsLifetime, "January 1, 1950 " + EmDash + " January 1, 1980"), error.Message);
        Assert.Equal([first], error.PageIds);
    }

    [Fact]
    public async Task Marriage_starting_before_birth()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var first = b.Person("First", true, "1950.01.01");
        var second = b.Person("Second", false, "1970.01.01");
        b.Relation(first, RelationType.Spouse, second, "1960.01.01-");

        var error = Assert.Single(Validate(b).Errors);
        Assert.Equal([second], error.PageIds);
    }

    [Fact]
    public async Task Complementary_spouse_relations_are_checked_once()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var first = b.Person("First", true, "1900.01.01", "1950.01.01");
        var second = b.Person("Second", false, "1960.01.01");
        b.Relation(first, RelationType.Spouse, second);

        Assert.Single(Validate(b).Errors);
    }

    [Fact]
    public async Task Existing_open_marriage_after_death_blocks_only_the_involved_pages()
    {
        var b = await RelationContextBuilder.CreateAsync();

        // pre-existing data: an open-ended marriage that starts after the husband died
        var husband = b.Person("Husband", true, "1900.01.01", "1950.01.01");
        var wife = b.Person("Wife", false, "1910.01.01");
        b.Relation(husband, RelationType.Spouse, wife, "1960.01.01-");

        var other = b.Person("Other", true, "1930.01.01");
        var otherFriend = b.Person("Friend", false, "1932.01.01");
        b.Relation(other, RelationType.Friend, otherFriend);

        // saving an unrelated page or relation is not blocked by it
        Assert.Empty(Validate(b, other).Errors);
        Assert.Empty(Validate(b, other, otherFriend).Errors);

        // saving one of the involved pages reports it
        foreach (var involved in new[] { husband, wife })
        {
            var error = Assert.Single(Validate(b, involved).Errors);
            Assert.StartsWith(string.Format(Texts.Admin_Validation_Page_MarriageExceedsLifetime, ""), error.Message);
            Assert.Equal([husband], error.PageIds);
        }
    }

    [Fact]
    public async Task Parent_loop_is_found_for_updated_pages()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var a = b.Person("A", true);
        var c = b.Person("C", true);
        b.Relation(a, RelationType.Parent, c);
        b.Relation(c, RelationType.Parent, a);

        var error = Assert.Single(Validate(b, a).Errors);
        Assert.Equal(Texts.Admin_Validation_Page_ParentLoop, error.Message);
        Assert.Contains(a, error.PageIds);
    }

    [Fact]
    public async Task Long_parent_loop_is_found()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var a = b.Person("A");
        var c = b.Person("C");
        var d = b.Person("D");
        b.Relation(a, RelationType.Parent, c);
        b.Relation(c, RelationType.Parent, d);
        b.Relation(d, RelationType.Parent, a);

        var error = Assert.Single(Validate(b, d).Errors);
        Assert.Equal(Texts.Admin_Validation_Page_ParentLoop, error.Message);
    }

    [Fact]
    public async Task Loops_are_checked_only_for_updated_pages()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var a = b.Person("A");
        var c = b.Person("C");
        b.Relation(a, RelationType.Parent, c);
        b.Relation(c, RelationType.Parent, a);

        Assert.Empty(Validate(b).Errors);
        Assert.Empty(Validate(b, Guid.Empty).Errors);
    }

    [Fact]
    public async Task Three_generations_without_loops()
    {
        var b = await RelationContextBuilder.CreateAsync();
        var kid = b.Person("Kid", true, "2000.01.01");
        var dad = b.Person("Dad", true, "1970.01.01");
        var mom = b.Person("Mom", false, "1972.01.01");
        var grandpa = b.Person("Grandpa", true, "1940.01.01");
        b.Relation(kid, RelationType.Parent, dad);
        b.Relation(kid, RelationType.Parent, mom);
        b.Relation(dad, RelationType.Parent, grandpa);

        Assert.Empty(Validate(b, kid, dad, mom, grandpa).Errors);
    }

    [Fact]
    public async Task Shared_ancestor_through_two_parents_is_not_a_loop()
    {
        var b = await RelationContextBuilder.CreateAsync();

        // the parents of Kid are cousins: their own parents are siblings, children of Great
        var great = b.Person("Great", true, "1900.01.01");
        var uncle = b.Person("Uncle", true, "1925.01.01");
        var aunt = b.Person("Aunt", false, "1927.01.01");
        var dad = b.Person("Dad", true, "1950.01.01");
        var mom = b.Person("Mom", false, "1952.01.01");
        var kid = b.Person("Kid", true, "1980.01.01");

        b.Relation(uncle, RelationType.Parent, great);
        b.Relation(aunt, RelationType.Parent, great);
        b.Relation(dad, RelationType.Parent, uncle);
        b.Relation(mom, RelationType.Parent, aunt);
        b.Relation(kid, RelationType.Parent, dad);
        b.Relation(kid, RelationType.Parent, mom);

        Assert.Empty(Validate(b, kid).Errors);
    }

    [Fact]
    public async Task ThrowIfInvalid_lists_page_titles_under_the_given_property()
    {
        var b = await RelationContextBuilder.CreateAsync();
        b.Person("Иванов Иван", true, "2000.01.01", "1990.01.01");

        var core = Validate(b);
        var ex = Assert.Throws<ValidationException>(() => core.ThrowIfInvalid(b.Context, "Facts"));

        var error = Assert.Single(ex.Errors);
        Assert.Equal("Facts", error.Key);
        Assert.Equal(Texts.Admin_Validation_Page_BirthAfterDeath + " (Иванов Иван)", error.Value);
    }

    [Fact]
    public async Task Multiple_errors_are_collected()
    {
        var b = await RelationContextBuilder.CreateAsync();
        b.Person("Ghost 1", true, "2000.01.01", "1990.01.01");
        b.Person("Ghost 2", true, "2000.01.01", "1990.01.01");

        Assert.Equal(2, Validate(b).Errors.Count);
    }

    private static ValidatorCore Validate(RelationContextBuilder builder, params Guid[] updated)
    {
        var core = new ValidatorCore();
        core.Validate(builder.Context, updated.Length > 0 ? updated : null);
        return core;
    }
}

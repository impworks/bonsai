using Bonsai.Areas.Front.Logic.Relations;
using Bonsai.Areas.Front.ViewModels.Page.InfoBlock;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Bonsai.Tests.Unit.Helpers;

namespace Bonsai.Tests.Unit.Relations;

/// <summary>
/// Inferred relations on the seeded demo family (en-US names).
/// Related pages are shown by their short name ("FirstName LastName" from the facts) when one exists.
/// </summary>
public class RelationsPresenterServiceTests
{
    [Fact]
    public async Task Root_person_sees_parents_wife_children_in_laws_pet_and_wedding()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await GetAsync(ts, SeedPages.Root);

        Assert.Equal(
            [
                "Relatives/0: Father = Петр Иванов",
                "Relatives/0: Mother = Екатерина Иванова",
                "Relatives/1: Wife = Анна Семенова",
                "Relatives/1: Children = Евгений Семенов, Екатерина Семенова",
                "Relatives/1: Father-in-law = Николай Семенов",
                "Relatives/1: Mother-in-law = Ирина Семенова",
                "Relatives/2: Pet = Барсик",
                "Pages/0: Event = " + SeedPages.Wedding
            ],
            Flatten(result)
        );

        Assert.True(result[0].IsMain);
        Assert.False(result[1].IsMain);
    }

    [Fact]
    public async Task Root_person_relation_details()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await GetAsync(ts, SeedPages.Root);
        var spouseGroup = result[0].Groups[1].Relations.ToList();

        var wife = Assert.Single(spouseGroup[0].Pages);
        Assert.Equal("Семенова_Анна_Николаевна", wife.Key);
        Assert.Equal("2010.05.05-", wife.Duration.ToString());
        Assert.Equal(SeedPages.Wedding, wife.RelationEvent.Title);
        Assert.Equal("Свадьба_Ивана_Иванова_и_Анны_Семеновой", wife.RelationEvent.Key);

        // children show their birth date as an open range
        var children = spouseGroup[1].Pages.ToList();
        Assert.Equal(["2012.02.03-", "2013.04.01-"], children.Select(x => x.Duration.ToString()));
        Assert.All(children, x => Assert.Null(x.RelationEvent));

        // parents have no duration
        var father = Assert.Single(result[0].Groups[0].Relations.First().Pages);
        Assert.Null(father.Duration);
        Assert.Equal("Иванов_Петр_Михайлович", father.Key);
    }

    [Fact]
    public async Task Mother_sees_both_husbands_in_marriage_order_son_grandchildren_and_daughter_in_law()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await GetAsync(ts, SeedPages.Mother);

        Assert.Equal(
            [
                "Relatives/0: Husband = Петр Иванов",
                "Relatives/0: Son = Иван Иванов",
                "Relatives/1: Husband = Олег Михайлов",
                "Relatives/2: Grandchildren = Евгений Семенов, Екатерина Семенова",
                "Relatives/2: Daughter-in-law = Анна Семенова",
                "Pages/0: Event = " + SeedPages.Wedding
            ],
            Flatten(result)
        );

        var husbands = result[0].Groups.Take(2).Select(x => x.Relations.First().Pages.Single().Duration.ToString());
        Assert.Equal(["1987.02.02-2000.03.02", "2000.04.02-2010.03.02"], husbands);
    }

    [Fact]
    public async Task Grandchild_sees_parents_sister_grandparents_and_vacation()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await GetAsync(ts, SeedPages.Son);

        Assert.Equal(
            [
                "Relatives/0: Father = Иван Иванов",
                "Relatives/0: Mother = Анна Семенова",
                "Relatives/0: Sister = Екатерина Семенова",
                "Relatives/0: Grandfathers = Петр Иванов, Николай Семенов",
                "Relatives/0: Grandmothers = Екатерина Иванова, Ирина Семенова",
                "Pages/0: Event = " + SeedPages.Vacation
            ],
            Flatten(result)
        );
    }

    [Fact]
    public async Task Daughter_sees_a_brother()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await GetAsync(ts, SeedPages.Daughter);

        Assert.Contains("Relatives/0: Brother = Евгений Семенов", Flatten(result));
    }

    [Fact]
    public async Task Wife_sees_husband_children_and_parents_in_law_of_the_husband_side()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await GetAsync(ts, SeedPages.Wife);

        Assert.Equal(
            [
                "Relatives/0: Father = Николай Семенов",
                "Relatives/0: Mother = Ирина Семенова",
                "Relatives/1: Husband = Иван Иванов",
                "Relatives/1: Children = Евгений Семенов, Екатерина Семенова",
                "Relatives/1: Father-in-law = Петр Иванов",
                "Relatives/1: Mother-in-law = Екатерина Иванова",
                "Relatives/2: Pet = Барсик",
                "Pages/0: Events = " + string.Join(", ", new[] { SeedPages.Wedding, SeedPages.Vacation }.Order(StringComparer.Ordinal))
            ],
            Flatten(result, sortNames: true)
        );
    }

    [Fact]
    public async Task Father_in_law_sees_son_in_law()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await GetAsync(ts, SeedPages.FatherInLaw);

        // the parents of the wife are not married to each other in the seed, so there is no spouse group:
        // the daughter is listed as a child "not from a spouse"
        Assert.Equal(
            [
                "Relatives/0: Daughter = Анна Семенова",
                "Relatives/0: Grandchildren = Евгений Семенов, Екатерина Семенова",
                "Relatives/0: Son-in-law = Иван Иванов",
                "Pages/0: Event = " + SeedPages.Wedding
            ],
            Flatten(result)
        );
    }

    [Fact]
    public async Task Pet_sees_its_owners()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await GetAsync(ts, SeedPages.Cat);

        Assert.Equal(["People/0: Owners = Иван Иванов, Анна Семенова"], Flatten(result));
    }

    [Fact]
    public async Task Event_sees_its_participants_ordered_by_birth()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await GetAsync(ts, SeedPages.Wedding);

        Assert.Equal(
            ["People/0: Participants = Петр Иванов, Екатерина Иванова, Николай Семенов, Ирина Семенова, Иван Иванов, Анна Семенова"],
            Flatten(result)
        );
    }

    [Fact]
    public async Task Location_without_relations_has_no_groups()
    {
        await using var ts = await TestServices.CreateAsync();

        Assert.Empty(await GetAsync(ts, SeedPages.Greece));
    }

    [Fact]
    public async Task Unknown_page_has_no_groups()
    {
        await using var ts = await TestServices.CreateAsync();

        Assert.Empty(await ts.Get<RelationsPresenterService>().GetRelationsForPage(Guid.NewGuid()));
    }

    [Fact]
    public async Task Half_sibling_child_from_another_partner()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);

        var dad = data.Person("Dad Smith", isMale: true, birth: "1950.01.01");
        var wife1 = data.Person("Wife One", isMale: false, birth: "1952.01.01");
        var wife2 = data.Person("Wife Two", isMale: false, birth: "1955.01.01");
        var kid1 = data.Person("Kid One", isMale: true, birth: "1975.01.01");
        var kid2 = data.Person("Kid Two", isMale: false, birth: "1985.01.01");
        var outside = data.Person("Kid Three", isMale: true, birth: "1990.01.01");

        data.Relation(dad, RelationType.Spouse, wife1, "1970.01.01-1980.01.01");
        data.Relation(dad, RelationType.Spouse, wife2, "1982.01.01-");
        data.Relation(kid1, RelationType.Parent, dad);
        data.Relation(kid1, RelationType.Parent, wife1);
        data.Relation(kid2, RelationType.Parent, dad);
        data.Relation(kid2, RelationType.Parent, wife2);
        data.Relation(outside, RelationType.Parent, dad);
        await data.SaveAsync();

        var dadView = Flatten(await ts.Get<RelationsPresenterService>().GetRelationsForPage(dad.Id));

        // the open-ended marriage sorts first (see FuzzyRange.CompareTo)
        Assert.Equal(
            [
                "Relatives/0: Wife = " + Shown(wife2),
                "Relatives/0: Daughter = " + Shown(kid2),
                "Relatives/1: Wife = " + Shown(wife1),
                "Relatives/1: Son = " + Shown(kid1),
                "Relatives/2: Son = " + Shown(outside)
            ],
            dadView
        );

        // half-siblings are siblings through the shared parent
        var kid1View = Flatten(await ts.Get<RelationsPresenterService>().GetRelationsForPage(kid1.Id));
        Assert.Contains("Relatives/0: Brother = " + Shown(outside), kid1View);
        Assert.Contains("Relatives/0: Sister = " + Shown(kid2), kid1View);
    }

    [Fact]
    public async Task Friends_and_colleagues_are_in_the_people_category()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);

        var me = data.Person("Me", isMale: true);
        var friend = data.Person("Friend", isMale: true);
        var colleague1 = data.Person("Colleague A", isMale: false, birth: "1980.01.01");
        var colleague2 = data.Person("Colleague B", isMale: true, birth: "1970.01.01");
        data.Relation(me, RelationType.Friend, friend);
        data.Relation(me, RelationType.Colleague, colleague1);
        data.Relation(me, RelationType.Colleague, colleague2);
        await data.SaveAsync();

        var view = Flatten(await ts.Get<RelationsPresenterService>().GetRelationsForPage(me.Id));

        Assert.Equal(
            [
                "People/0: Friend = " + Shown(friend),
                "People/0: Colleagues = " + Shown(colleague2) + ", " + Shown(colleague1)
            ],
            view
        );
    }

    [Fact(Skip = "BUG: PagesManagerService.MapLivingBeingOverview (PagesManagerService.cs:642) stores Gender = (IsMale == true), so an unknown gender becomes 'female' and the generic 'Parent' definition never matches")]
    public async Task Parent_of_unknown_gender_is_shown_as_parent()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);

        var kid = data.Person("Kid", isMale: true);
        var parent = data.Person("Parent Unknown");
        data.Relation(kid, RelationType.Parent, parent);
        await data.SaveAsync();

        var view = Flatten(await ts.Get<RelationsPresenterService>().GetRelationsForPage(kid.Id));

        Assert.Equal(["Relatives/0: Parent = " + Shown(parent)], view);
    }

    #region Helpers

    /// <summary>
    /// The name the presenter shows for a page: its short name when the facts give one, otherwise the title.
    /// </summary>
    private static string Shown(Page page) => page.LivingBeingOverview?.ShortName ?? page.Title;

    private static async Task<IReadOnlyList<RelationCategoryVM>> GetAsync(TestServices ts, string title)
    {
        var id = await SeedPages.IdAsync(ts.Db, title);
        return await ts.Get<RelationsPresenterService>().GetRelationsForPage(id);
    }

    /// <summary>
    /// Flattens the result into "Category/GroupIndex: Relation = Page, Page" lines.
    /// Pages without a birth date come in database order, so sortNames orders them for stable assertions.
    /// </summary>
    private static List<string> Flatten(IReadOnlyList<RelationCategoryVM> cats, bool sortNames = false)
    {
        var lines = new List<string>();
        foreach (var cat in cats)
        {
            for (var i = 0; i < cat.Groups.Count; i++)
            {
                foreach (var rel in cat.Groups[i].Relations)
                {
                    var names = rel.Pages.Select(x => x.Title);
                    if (sortNames)
                        names = names.Order(StringComparer.Ordinal);

                    lines.Add($"{cat.Title}/{i}: {rel.Title} = {string.Join(", ", names)}");
                }
            }
        }

        return lines;
    }

    #endregion
}

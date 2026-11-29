using Bonsai.Areas.Front.Logic.Relations;
using Bonsai.Data.Models;

namespace Bonsai.Tests.Unit.Relations;

/// <summary>
/// Parsing of the relation path mini-language used by RelationsPresenterService.
/// </summary>
public class RelationDefinitionTests
{
    [Fact]
    public void Single_path_with_genders()
    {
        var def = new RelationDefinition("!Spouse:f Parent:m", "Father-in-law");

        var path = Assert.Single(def.Paths);
        Assert.True(path.IsBound);
        Assert.False(path.IsExcluded);
        Assert.Equal(2, path.Segments.Count);
        Assert.Equal(RelationType.Spouse, path.Segments[0].Type);
        Assert.False(path.Segments[0].Gender);
        Assert.Equal(RelationType.Parent, path.Segments[1].Type);
        Assert.True(path.Segments[1].Gender);
    }

    [Fact]
    public void Included_and_excluded_paths()
    {
        var def = new RelationDefinition("Parent-Parent:m-Parent:f", "Parent", "Parents");

        Assert.Equal(3, def.Paths.Count);
        Assert.False(def.Paths[0].IsExcluded);
        Assert.True(def.Paths[1].IsExcluded);
        Assert.True(def.Paths[2].IsExcluded);
        Assert.Null(def.Paths[0].Segments[0].Gender);
        Assert.True(def.Paths[1].Segments[0].Gender);
        Assert.False(def.Paths[2].Segments[0].Gender);
    }

    [Fact]
    public void Intersection_paths()
    {
        var def = new RelationDefinition("!Spouse Child+Child", "Child");

        Assert.Equal(2, def.Paths.Count);
        Assert.All(def.Paths, x => Assert.False(x.IsExcluded));
        Assert.True(def.Paths[0].IsBound);
        Assert.False(def.Paths[1].IsBound);
        Assert.Equal([RelationType.Spouse, RelationType.Child], def.Paths[0].Segments.Select(x => x.Type));
    }

    [Fact]
    public void Segment_types_are_case_insensitive()
    {
        var def = new RelationDefinition("eventvisitor", "x");
        Assert.Equal(RelationType.EventVisitor, def.Paths[0].Segments[0].Type);
    }

    [Fact]
    public void Unknown_relation_type_throws()
    {
        Assert.Throws<ArgumentException>(() => new RelationDefinition("Cousin", "x"));
    }

    [Theory]
    [InlineData(1, true, "Son")]
    [InlineData(1, false, "Daughter")]
    [InlineData(1, null, "Child")]
    [InlineData(2, true, "Children")]
    [InlineData(5, null, "Children")]
    public void GetName_picks_the_form_by_count_and_gender(int count, bool? isMale, string expected)
    {
        var def = new RelationDefinition("Child", "Son|Daughter|Child", "Children");
        Assert.Equal(expected, def.GetName(count, isMale));
    }

    [Theory]
    [InlineData(true, "Wife")]
    [InlineData(false, "Wife")]
    [InlineData(null, "Wife")]
    public void GetName_falls_back_to_the_first_form(bool? isMale, string expected)
    {
        var def = new RelationDefinition("!Spouse:f", "Wife");
        Assert.Equal(expected, def.GetName(1, isMale));
    }
}

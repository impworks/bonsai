using Bonsai.Code.DomainModel.Relations;
using Bonsai.Data.Models;

namespace Bonsai.Tests.Unit.Relations;

/// <summary>
/// The relation binding map and the complementary relation map.
/// </summary>
public class RelationHelperTests
{
    [Theory]
    [InlineData(RelationType.Parent, RelationType.Child)]
    [InlineData(RelationType.StepParent, RelationType.StepChild)]
    [InlineData(RelationType.Pet, RelationType.Owner)]
    [InlineData(RelationType.Location, RelationType.LocationInhabitant)]
    [InlineData(RelationType.Event, RelationType.EventVisitor)]
    public void Complementary_relations_are_pairs(RelationType a, RelationType b)
    {
        Assert.Equal(b, RelationHelper.ComplementaryRelations[a]);
        Assert.Equal(a, RelationHelper.ComplementaryRelations[b]);
    }

    [Theory]
    [InlineData(RelationType.Spouse)]
    [InlineData(RelationType.Friend)]
    [InlineData(RelationType.Colleague)]
    [InlineData(RelationType.Other)]
    public void Symmetric_relations_are_their_own_complement(RelationType type)
    {
        Assert.Equal(type, RelationHelper.ComplementaryRelations[type]);
    }

    [Fact]
    public void Every_relation_type_has_a_complement_and_the_map_is_an_involution()
    {
        foreach (var type in Enum.GetValues<RelationType>())
        {
            Assert.True(RelationHelper.ComplementaryRelations.TryGetValue(type, out var comp), $"{type} has no complement");
            Assert.Equal(type, RelationHelper.ComplementaryRelations[comp]);
        }
    }

    [Fact]
    public void Every_allowed_binding_has_its_complementary_binding()
    {
        foreach (var binding in RelationHelper.RelationBindingsMap)
        {
            foreach (var type in binding.RelationTypes)
            {
                var comp = RelationHelper.ComplementaryRelations[type];
                Assert.True(
                    RelationHelper.IsRelationAllowed(binding.DestinationType, binding.SourceType, comp),
                    $"{binding.SourceType} -{type}-> {binding.DestinationType} is allowed, but the inverse {comp} is not"
                );
            }
        }
    }

    [Theory]
    [InlineData(PageType.Person, PageType.Person, RelationType.Parent, true)]
    [InlineData(PageType.Person, PageType.Person, RelationType.Child, true)]
    [InlineData(PageType.Person, PageType.Person, RelationType.Spouse, true)]
    [InlineData(PageType.Person, PageType.Person, RelationType.StepParent, true)]
    [InlineData(PageType.Person, PageType.Person, RelationType.Friend, true)]
    [InlineData(PageType.Person, PageType.Person, RelationType.Colleague, true)]
    [InlineData(PageType.Person, PageType.Pet, RelationType.Pet, true)]
    [InlineData(PageType.Pet, PageType.Person, RelationType.Owner, true)]
    [InlineData(PageType.Person, PageType.Location, RelationType.Location, true)]
    [InlineData(PageType.Location, PageType.Person, RelationType.LocationInhabitant, true)]
    [InlineData(PageType.Person, PageType.Event, RelationType.Event, true)]
    [InlineData(PageType.Event, PageType.Person, RelationType.EventVisitor, true)]
    [InlineData(PageType.Person, PageType.Pet, RelationType.Parent, false)]
    [InlineData(PageType.Pet, PageType.Pet, RelationType.Spouse, false)]
    [InlineData(PageType.Person, PageType.Person, RelationType.Pet, false)]
    [InlineData(PageType.Pet, PageType.Person, RelationType.Pet, false)]
    [InlineData(PageType.Location, PageType.Event, RelationType.Location, false)]
    [InlineData(PageType.Event, PageType.Event, RelationType.Event, false)]
    [InlineData(PageType.Person, PageType.Person, RelationType.EventVisitor, false)]
    public void IsRelationAllowed_follows_the_binding_map(PageType source, PageType target, RelationType type, bool expected)
    {
        Assert.Equal(expected, RelationHelper.IsRelationAllowed(source, target, type));
    }

    [Theory]
    [InlineData(PageType.Other, PageType.Person, true)]
    [InlineData(PageType.Event, PageType.Other, true)]
    [InlineData(PageType.Other, PageType.Other, true)]
    [InlineData(PageType.Person, PageType.Person, false)]
    [InlineData(PageType.Person, PageType.Location, false)]
    public void Other_relation_requires_an_Other_page_on_either_side(PageType source, PageType target, bool expected)
    {
        Assert.Equal(expected, RelationHelper.IsRelationAllowed(source, target, RelationType.Other));
    }

    [Theory]
    [InlineData(PageType.Other, PageType.Person, RelationType.Parent)]
    [InlineData(PageType.Person, PageType.Other, RelationType.Friend)]
    public void Other_pages_allow_only_the_Other_relation(PageType source, PageType target, RelationType type)
    {
        Assert.False(RelationHelper.IsRelationAllowed(source, target, type));
    }

    [Fact]
    public void Suggested_page_types()
    {
        Assert.Equal([PageType.Person], RelationHelper.SuggestSourcePageTypes(RelationType.Parent));
        Assert.Equal([PageType.Person], RelationHelper.SuggestDestinationPageTypes(RelationType.Parent));
        Assert.Equal([PageType.Person], RelationHelper.SuggestSourcePageTypes(RelationType.Pet));
        Assert.Equal([PageType.Pet], RelationHelper.SuggestDestinationPageTypes(RelationType.Pet));
        Assert.Equal([PageType.Event], RelationHelper.SuggestSourcePageTypes(RelationType.EventVisitor));
        Assert.Equal([PageType.Location], RelationHelper.SuggestDestinationPageTypes(RelationType.Location));
        Assert.Empty(RelationHelper.SuggestSourcePageTypes(RelationType.Other));
    }

    [Theory]
    [InlineData(RelationType.Spouse, true)]
    [InlineData(RelationType.Parent, false)]
    [InlineData(RelationType.Friend, false)]
    [InlineData(RelationType.Event, false)]
    public void Only_spouse_relations_can_reference_an_event(RelationType type, bool expected)
    {
        Assert.Equal(expected, RelationHelper.IsRelationEventReferenceAllowed(type));
    }

    [Theory]
    [InlineData(RelationType.Spouse, true)]
    [InlineData(RelationType.Pet, true)]
    [InlineData(RelationType.Owner, true)]
    [InlineData(RelationType.StepParent, true)]
    [InlineData(RelationType.StepChild, true)]
    [InlineData(RelationType.Location, true)]
    [InlineData(RelationType.LocationInhabitant, true)]
    [InlineData(RelationType.Parent, false)]
    [InlineData(RelationType.Child, false)]
    [InlineData(RelationType.Friend, false)]
    [InlineData(RelationType.Event, false)]
    [InlineData(RelationType.EventVisitor, false)]
    [InlineData(RelationType.Other, false)]
    public void Duration_is_allowed_for_time_bound_relations(RelationType type, bool expected)
    {
        Assert.Equal(expected, RelationHelper.IsRelationDurationAllowed(type));
    }

    [Fact]
    public void Duration_rules_are_symmetric_for_complementary_relations()
    {
        foreach (var (type, comp) in RelationHelper.ComplementaryRelations)
            Assert.Equal(RelationHelper.IsRelationDurationAllowed(type), RelationHelper.IsRelationDurationAllowed(comp));
    }
}

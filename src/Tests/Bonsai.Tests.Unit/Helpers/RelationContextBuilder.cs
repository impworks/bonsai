using Bonsai.Code.DomainModel.Relations;
using Bonsai.Code.Utils.Date;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;

namespace Bonsai.Tests.Unit.Helpers;

/// <summary>
/// Builds a <see cref="RelationContext"/> in memory.
/// RelationContext has private setters, so the builder loads an empty context from an Empty template
/// database (no pages, no relations) and fills it through the public Augment methods.
/// </summary>
public sealed class RelationContextBuilder
{
    private RelationContextBuilder(RelationContext context)
    {
        Context = context;
    }

    public RelationContext Context { get; }

    public static async Task<RelationContextBuilder> CreateAsync()
    {
        await using var db = await TestDatabase.CreateAsync(DbTemplate.Empty);
        await using var ctx = db.CreateContext();
        return new RelationContextBuilder(await RelationContext.LoadContextAsync(ctx));
    }

    /// <summary>
    /// Adds a person page. Dates use the FuzzyDate format.
    /// </summary>
    public Guid Person(string title, bool? isMale = null, string birth = null, string death = null, PageType type = PageType.Person)
    {
        var id = Guid.NewGuid();
        Context.Augment(new RelationContext.PageExcerpt
        {
            Id = id,
            Title = title,
            Key = title.Replace(' ', '_'),
            Type = type,
            Gender = isMale,
            BirthDate = FuzzyDate.TryParse(birth),
            DeathDate = FuzzyDate.TryParse(death),
            IsDead = death != null
        });
        return id;
    }

    /// <summary>
    /// Adds a relation and its complementary relation, like the editor does.
    /// "Relation(a, Parent, b)" means "b is a parent of a".
    /// </summary>
    public void Relation(Guid source, RelationType type, Guid target, string duration = null)
    {
        var range = FuzzyRange.TryParse(duration);

        Context.Augment(new RelationContext.RelationExcerpt
        {
            Id = Guid.NewGuid(),
            SourceId = source,
            DestinationId = target,
            Type = type,
            Duration = range,
            IsComplementary = false
        });

        Context.Augment(new RelationContext.RelationExcerpt
        {
            Id = Guid.NewGuid(),
            SourceId = target,
            DestinationId = source,
            Type = RelationHelper.ComplementaryRelations[type],
            Duration = range,
            IsComplementary = true
        });
    }
}

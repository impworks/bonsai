using Bonsai.Areas.Admin.Logic.Changesets;
using Bonsai.Data.Models;

namespace Bonsai.Tests.Unit.Admin;

public class ChangesetHelperTests
{
    private static readonly object State = new();

    [Fact]
    public void Missing_previous_state_means_created()
    {
        Assert.Equal(ChangesetType.Created, ChangesetHelper.GetChangeType(null, State, null));
    }

    [Fact]
    public void Missing_next_state_means_removed()
    {
        Assert.Equal(ChangesetType.Removed, ChangesetHelper.GetChangeType(State, null, null));
    }

    [Fact]
    public void Both_states_mean_updated()
    {
        Assert.Equal(ChangesetType.Updated, ChangesetHelper.GetChangeType(State, new object(), null));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_reverted_changeset_id_always_means_restored(bool hasPrev, bool hasNext)
    {
        var type = ChangesetHelper.GetChangeType(hasPrev ? State : null, hasNext ? State : null, Guid.NewGuid());

        Assert.Equal(ChangesetType.Restored, type);
    }
}

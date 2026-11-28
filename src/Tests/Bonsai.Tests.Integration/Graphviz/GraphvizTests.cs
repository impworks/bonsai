using Bonsai.Areas.Admin.Logic.Tree;
using Bonsai.Code.Services.Config;
using Bonsai.Code.Services.Graphviz;
using Bonsai.Code.Services.Jobs;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Bonsai.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bonsai.Tests.Integration.Graphviz;

/// <summary>
/// The real Graphviz "dot" binary through GraphvizService and the full TreeLayoutJob.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Requires", "graphviz")]
public class GraphvizTests
{
    [Fact]
    public async Task RenderAsync_lays_out_a_batch_of_graphs_in_order()
    {
        ExternalTools.Require(ExternalTools.Dot);
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var graphviz = ts.Get<IGraphvizService>();

        // graphs of different depth, so the order of the results is observable via the height and the node names
        var sources = new[]
        {
            "digraph g1 { a1 -> b1; }",
            "digraph g2 { a2 -> b2; b2 -> c2; c2 -> d2; }",
            "digraph g3 { x3; }",
            "digraph g4 { a4 -> b4; a4 -> c4; b4 -> d4; c4 -> d4; d4 -> e4; }"
        };

        var result = await graphviz.RenderAsync(sources, TestContext.Current.CancellationToken);

        Assert.Equal(sources.Length, result.Count);
        Assert.Equal(["a1", "b1"], result[0].Nodes.Keys.Order());
        Assert.Equal(["a2", "b2", "c2", "d2"], result[1].Nodes.Keys.Order());
        Assert.Equal(["x3"], result[2].Nodes.Keys);
        Assert.Equal(["a4", "b4", "c4", "d4", "e4"], result[3].Nodes.Keys.Order());

        foreach (var layout in result)
        {
            Assert.False(double.IsNaN(layout.Height));
            Assert.True(layout.Height > 0, "Height must be positive.");
            foreach (var (name, pos) in layout.Nodes)
            {
                Assert.False(double.IsNaN(pos.X), $"X of {name}");
                Assert.False(double.IsNaN(pos.Y), $"Y of {name}");
                Assert.InRange(pos.Y, 0, layout.Height);
            }
        }

        // a deeper graph is taller; rank direction is top to bottom, so a parent is above its child
        Assert.True(result[1].Height > result[0].Height);
        Assert.True(result[1].Nodes["a2"].Y > result[1].Nodes["d2"].Y);
    }

    [Fact]
    public async Task RenderAsync_with_empty_batch_returns_nothing()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var graphviz = ts.Get<IGraphvizService>();

        var result = await graphviz.RenderAsync([], TestContext.Current.CancellationToken);

        Assert.Empty(result);
    }

    [Theory]
    [InlineData("digraph { a -> ; }")]
    [InlineData("this is not dot at all {")]
    public async Task RenderAsync_with_malformed_source_throws(string source)
    {
        ExternalTools.Require(ExternalTools.Dot);
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var graphviz = ts.Get<IGraphvizService>();

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => graphviz.RenderAsync(["digraph ok { a -> b; }", source], TestContext.Current.CancellationToken));

        Assert.IsNotType<GraphvizNotFoundException>(ex);
    }
}

/// <summary>
/// Full TreeLayoutJob run. Lives in the global-state collection, because the job reads the
/// process-wide dynamic config cache (TreeKinds) that the hosted app also uses.
/// </summary>
[Collection(GlobalStateCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Requires", "graphviz")]
public class TreeLayoutJobTests
{
    private static readonly TreeKind[] PartialKinds = [TreeKind.CloseFamily, TreeKind.Ancestors, TreeKind.Descendants];

    [Fact]
    public async Task TreeLayoutJob_builds_full_and_partial_trees_for_seeded_family()
    {
        ExternalTools.Require(ExternalTools.Dot);
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Seeded);

        await EnableAllTreeKindsAsync(ts);
        try
        {
            var job = ts.Get<TreeLayoutJob>();
            await ((IJob) job).ExecuteAsync(null, ct);
        }
        finally
        {
            GlobalState.ResetDynamicConfigCache();
        }

        await using var db = ts.Database.CreateContext();
        var persons = await db.Pages.Where(x => x.Type == PageType.Person && !x.IsDeleted).ToListAsync(ct);
        var layouts = await db.TreeLayouts.ToListAsync(ct);
        Assert.NotEmpty(persons);

        // full tree: every person is linked to a layout, the seeded family is one connected graph
        Assert.All(persons, p => Assert.NotNull(p.TreeLayoutId));
        var fullIds = persons.Select(x => x.TreeLayoutId!.Value).Distinct().ToList();
        var fullTree = Assert.Single(fullIds);
        var fullLayout = Assert.Single(layouts, x => x.Id == fullTree);
        Assert.Null(fullLayout.PageId);

        var fullJson = AssertValidLayout(fullLayout.LayoutJson);
        var fullPersonIds = GetPersonIds(fullJson);
        Assert.All(persons, p => Assert.Contains(p.Id.ToString(), fullPersonIds));

        // non-person pages never get a tree
        Assert.All(await db.Pages.Where(x => x.Type != PageType.Person).ToListAsync(ct), p => Assert.Null(p.TreeLayoutId));

        // partial trees: one per person and kind, rooted at that person
        foreach (var kind in PartialKinds)
        {
            var ofKind = layouts.Where(x => x.Kind == kind).ToList();
            Assert.Equal(persons.Count, ofKind.Count);
            Assert.Equal(persons.Select(x => x.Id).Order(), ofKind.Select(x => x.PageId!.Value).Order());

            foreach (var layout in ofKind)
            {
                var json = AssertValidLayout(layout.LayoutJson);
                Assert.Contains(layout.PageId!.Value.ToString(), GetPersonIds(json));
            }
        }

        // nothing else was produced
        Assert.Equal(1 + PartialKinds.Length * persons.Count, layouts.Count);
    }

    [Fact]
    public async Task TreeLayoutJob_rerun_replaces_previous_layouts()
    {
        ExternalTools.Require(ExternalTools.Dot);
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Seeded);

        await EnableAllTreeKindsAsync(ts);
        try
        {
            await ((IJob) ts.Get<TreeLayoutJob>()).ExecuteAsync(null, ct);
            int firstCount;
            await using (var db = ts.Database.CreateContext())
                firstCount = await db.TreeLayouts.CountAsync(ct);

            using var scope = ts.CreateScope();
            var job = scope.ServiceProvider.GetService(typeof(TreeLayoutJob));
            await ((IJob) job!).ExecuteAsync(null, ct);

            await using (var db = ts.Database.CreateContext())
            {
                Assert.Equal(firstCount, await db.TreeLayouts.CountAsync(ct));
                var linked = await db.Pages.Where(x => x.TreeLayoutId != null).Select(x => x.TreeLayoutId).Distinct().ToListAsync(ct);
                var existing = await db.TreeLayouts.Select(x => (Guid?) x.Id).ToListAsync(ct);
                Assert.All(linked, id => Assert.Contains(id, existing));
            }
        }
        finally
        {
            GlobalState.ResetDynamicConfigCache();
        }
    }

    /// <summary>
    /// The default dynamic config of a fresh database only enables the full tree (the app enables all kinds
    /// in its "PrepareConfig" startup task in demo mode). Do the same here.
    /// </summary>
    private static async Task EnableAllTreeKindsAsync(TestServices ts)
    {
        await using (var db = ts.Database.CreateContext())
        {
            var wrapper = await db.DynamicConfig.FirstAsync();
            var cfg = JsonConvert.DeserializeObject<DynamicConfig>(wrapper.Value);
            cfg.TreeKinds = TreeKind.FullTree | TreeKind.CloseFamily | TreeKind.Ancestors | TreeKind.Descendants;
            wrapper.Value = JsonConvert.SerializeObject(cfg);
            await db.SaveChangesAsync();
        }

        GlobalState.ResetDynamicConfigCache();
    }

    private static JObject AssertValidLayout(string json)
    {
        Assert.False(string.IsNullOrWhiteSpace(json));
        var obj = JObject.Parse(json);

        Assert.Equal("root", obj.Value<string>("id"));
        Assert.True(obj.Value<double>("width") > 0, "width");
        Assert.True(obj.Value<double>("height") > 0, "height");
        Assert.NotEmpty((JArray) obj["children"]!);
        Assert.IsType<JArray>(obj["edges"]);

        foreach (var child in obj["children"]!)
        {
            Assert.False(string.IsNullOrEmpty(child.Value<string>("id")));
            Assert.NotNull(child["x"]);
            Assert.NotNull(child["y"]);
        }

        return obj;
    }

    private static HashSet<string> GetPersonIds(JObject layout)
    {
        return layout["children"]!
               .Where(x => x["info"] is JObject)
               .Select(x => x.Value<string>("id"))
               .ToHashSet();
    }
}

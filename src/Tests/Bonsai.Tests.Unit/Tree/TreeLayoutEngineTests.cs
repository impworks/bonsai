using Bonsai.Areas.Admin.Logic.Tree;
using Bonsai.Areas.Admin.ViewModels.Tree;
using Bonsai.Code.Services.Graphviz;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using NSubstitute;

namespace Bonsai.Tests.Unit.Tree;

/// <summary>
/// TreeLayoutEngine on top of a deterministic fake of Graphviz: output JSON shape, geometry and determinism.
/// </summary>
public class TreeLayoutEngineTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Three generations: Dad + Mom with two kids; Kid One married with one grandchild.
    /// </summary>
    private static TreeLayoutVM Family()
    {
        return new TreeLayoutVM
        {
            Persons =
            [
                Person("p-dad", "Dad", true),
                Person("p-mom", "Mom", false),
                Person("p-kid1", "Kid One", true, "r-parents"),
                Person("p-kid2", "Kid Two", false, "r-parents"),
                Person("p-wife", "Kid One Wife", false),
                Person("p-grand", "Grandchild", true, "r-kid1")
            ],
            Relations =
            [
                new TreeRelationVM { Id = "r-parents", From = "p-dad", To = "p-mom" },
                new TreeRelationVM { Id = "r-kid1", From = "p-kid1", To = "p-wife" }
            ]
        };
    }

    [Fact]
    public async Task Output_has_the_shape_the_front_end_expects()
    {
        var json = await LayoutAsync(Family());

        Assert.Equal("root", (string) json["id"]);
        Assert.True((double) json["width"] > 0);
        Assert.True((double) json["height"] > 0);

        var children = (JArray) json["children"];
        var cards = children.Where(x => x["info"] != null).ToList();
        var unions = children.Where(x => x["info"] == null).ToList();

        Assert.Equal(["p-dad", "p-grand", "p-kid1", "p-kid2", "p-mom", "p-wife"], cards.Select(x => (string) x["id"]).Order(StringComparer.Ordinal));
        Assert.All(cards, c =>
        {
            Assert.Equal(300, (double) c["width"]);
            Assert.Equal(100, (double) c["height"]);
            Assert.Equal((string) c["label"], (string) c["info"]["Name"]);
            Assert.Equal((string) c["id"], (string) c["info"]["Id"]);
        });

        Assert.Equal(["r-kid1", "r-parents"], unions.Select(x => (string) x["id"]).Order(StringComparer.Ordinal));
        Assert.All(unions, u => Assert.Equal(1, (double) u["width"]));

        var edges = (JArray) json["edges"];
        Assert.NotEmpty(edges);
        Assert.All(edges, e =>
        {
            Assert.Single((JArray) e["sources"]);
            Assert.Single((JArray) e["targets"]);
            var section = (JObject) ((JArray) e["sections"])[0];
            Assert.NotNull(section["startPoint"]["x"]);
            Assert.NotNull(section["endPoint"]["y"]);
            Assert.NotNull(section["bendPoints"]);
        });

        // every card lies inside the canvas
        Assert.All(cards, c =>
        {
            Assert.True((double) c["x"] >= 0);
            Assert.True((double) c["y"] >= 0);
            Assert.True((double) c["x"] + (double) c["width"] <= (double) json["width"]);
            Assert.True((double) c["y"] + (double) c["height"] <= (double) json["height"]);
        });
    }

    [Fact]
    public async Task Generations_are_rows_and_spouses_stand_side_by_side()
    {
        var json = await LayoutAsync(Family());
        var c = Cards(json);

        Assert.Equal(Y(c["p-dad"]), Y(c["p-mom"]));
        Assert.Equal(Y(c["p-kid1"]), Y(c["p-kid2"]));
        Assert.Equal(Y(c["p-kid1"]), Y(c["p-wife"]));
        Assert.True(Y(c["p-dad"]) < Y(c["p-kid1"]));
        Assert.True(Y(c["p-kid1"]) < Y(c["p-grand"]));

        // a couple is one block: card width (300) plus the couple gap (60) apart
        Assert.Equal(360, Math.Abs(X(c["p-dad"]) - X(c["p-mom"])));
        Assert.Equal(360, Math.Abs(X(c["p-kid1"]) - X(c["p-wife"])));

        // the union point sits between the spouses
        var union = ((JArray) json["children"]).Single(x => (string) x["id"] == "r-parents");
        var left = Math.Min(X(c["p-dad"]), X(c["p-mom"])) + 300;
        var right = Math.Max(X(c["p-dad"]), X(c["p-mom"]));
        Assert.InRange((double) union["x"], left, right);
    }

    [Fact]
    public async Task Bottom_to_top_mirrors_the_rows()
    {
        var down = await LayoutAsync(Family());
        var up = await LayoutAsync(Family(), direction: TreeDirection.BottomToTop);

        var height = (double) down["height"];
        Assert.Equal(height, (double) up["height"]);
        Assert.Equal((double) down["width"], (double) up["width"]);

        var cd = Cards(down);
        var cu = Cards(up);
        foreach (var id in cd.Keys)
        {
            Assert.Equal(X(cd[id]), X(cu[id]));
            Assert.Equal(height - (Y(cd[id]) + 100), Y(cu[id]), 6);
        }

        Assert.True(Y(cu["p-dad"]) > Y(cu["p-grand"]));
    }

    [Fact]
    public async Task Compact_view_uses_smaller_cards()
    {
        var full = await LayoutAsync(Family());
        var compact = await LayoutAsync(Family(), view: TreeViewMode.Compact);

        Assert.All(Cards(compact).Values, c =>
        {
            Assert.Equal(150, (double) c["width"]);
            Assert.Equal(76, (double) c["height"]);
        });
        Assert.True((double) compact["width"] < (double) full["width"]);

        var cc = Cards(compact);
        Assert.Equal(180, Math.Abs(X(cc["p-dad"]) - X(cc["p-mom"]))); // 150 + couple gap 30
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Layout_is_deterministic_and_independent_of_input_order(bool exhaustive)
    {
        var first = await LayoutRawAsync(Family(), exhaustive);
        var second = await LayoutRawAsync(Family(), exhaustive);

        var shuffled = Family();
        shuffled.Persons = shuffled.Persons.Reverse().ToList();
        shuffled.Relations = shuffled.Relations.Reverse().ToList();
        var third = await LayoutRawAsync(shuffled, exhaustive);

        Assert.Equal(first, second);
        Assert.Equal(first, third);
    }

    [Fact]
    public async Task Partial_layout_runs_dot_once_and_exhaustive_search_tries_many_orders()
    {
        var single = new FakeGraphvizService();
        await new TreeLayoutEngine(single).LayoutAsync(Family(), false, TreeDirection.TopToBottom, TreeViewMode.Default, Token);
        Assert.Equal(1, single.Calls);
        Assert.Single(single.Sources);

        var many = new FakeGraphvizService();
        await new TreeLayoutEngine(many).LayoutAsync(Family(), true, TreeDirection.TopToBottom, TreeViewMode.Default, Token);
        Assert.True(many.Sources.Count >= 8, $"expected at least 8 candidate orders, got {many.Sources.Count}");
        Assert.True(many.Calls > 1);

        // the candidates are the same graph declared in different orders
        Assert.All(many.Sources, s => Assert.StartsWith("digraph G {", s));
        Assert.True(many.Sources.Distinct().Count() > 1);
    }

    [Fact]
    public async Task Single_person_tree()
    {
        var json = await LayoutAsync(new TreeLayoutVM { Persons = [Person("p-1", "Alone", true)], Relations = [] });

        var card = Assert.Single((JArray) json["children"]);
        Assert.Equal("p-1", (string) card["id"]);
        Assert.Empty((JArray) json["edges"]);
        Assert.Equal(30, (double) card["x"]); // canvas margin
        Assert.Equal(360, (double) json["width"]);
    }

    [Fact]
    public async Task Unusable_graphviz_output_fails_the_layout()
    {
        var graphviz = Substitute.For<IGraphvizService>();
        graphviz.RenderAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
                .Returns(ci => Task.FromResult<IReadOnlyList<GraphvizLayout>>(
                    ci.Arg<IReadOnlyList<string>>().Select(_ => new GraphvizLayout { Height = double.NaN, Nodes = new Dictionary<string, GraphvizPoint>() }).ToList()));

        await Assert.ThrowsAnyAsync<Exception>(() => new TreeLayoutEngine(graphviz).LayoutAsync(Family(), false, TreeDirection.TopToBottom, TreeViewMode.Default, Token));
    }

    [Fact]
    public async Task Engine_from_DI_uses_the_registered_graphviz_service()
    {
        var fake = new FakeGraphvizService();
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty, s => s.AddSingleton<IGraphvizService>(fake));

        var engine = ts.Get<TreeLayoutEngine>();
        var json = await engine.LayoutAsync(Family(), false, TreeDirection.TopToBottom, TreeViewMode.Default, Token);

        Assert.Equal(1, fake.Calls);
        Assert.StartsWith("{\"id\":\"root\"", json);
    }

    #region Helpers

    private static TreePersonVM Person(string id, string name, bool isMale, string parents = null)
    {
        return new TreePersonVM { Id = id, Name = name, IsMale = isMale, Parents = parents, Birth = "1990", Url = "/p/" + id };
    }

    private static Task<string> LayoutRawAsync(TreeLayoutVM data, bool exhaustive = false, TreeDirection direction = TreeDirection.TopToBottom, TreeViewMode view = TreeViewMode.Default)
    {
        return new TreeLayoutEngine(new FakeGraphvizService()).LayoutAsync(data, exhaustive, direction, view, Token);
    }

    private static async Task<JObject> LayoutAsync(TreeLayoutVM data, bool exhaustive = false, TreeDirection direction = TreeDirection.TopToBottom, TreeViewMode view = TreeViewMode.Default)
    {
        return JObject.Parse(await LayoutRawAsync(data, exhaustive, direction, view));
    }

    private static Dictionary<string, JToken> Cards(JObject json)
    {
        return ((JArray) json["children"]).Where(x => x["info"] != null).ToDictionary(x => (string) x["id"]);
    }

    private static double X(JToken card) => (double) card["x"];

    private static double Y(JToken card) => (double) card["y"];

    #endregion
}

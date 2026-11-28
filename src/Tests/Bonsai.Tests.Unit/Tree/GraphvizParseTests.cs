using Bonsai.Code.Services.Graphviz;
using Newtonsoft.Json;

namespace Bonsai.Tests.Unit.Tree;

/// <summary>
/// Parsing of the concatenated "dot -Tjson" output (GraphvizService.Parse), without running Graphviz.
/// </summary>
public class GraphvizParseTests
{
    private const string FirstGraph = """
        {
          "name": "G",
          "directed": true,
          "strict": false,
          "bb": "0,0,454,234",
          "rankdir": "TB",
          "_subgraph_cnt": 0,
          "objects": [
            { "_gvid": 0, "name": "b0", "height": "1.3889", "pos": "227,184", "width": "5.0" },
            { "_gvid": 1, "name": "b1", "height": "1.3889", "pos": "113.5,50", "width": "3.1528" }
          ],
          "edges": [
            { "_gvid": 0, "tail": 0, "head": 1, "pos": "e,113.5,100 227,134 113.5,100" }
          ]
        }
        """;

    private const string SecondGraph = """
        {"name":"G","directed":true,"bb":"0,0,100.25,72.5","objects":[{"_gvid":0,"name":"b0","pos":"50.125,36.25"}]}
        """;

    [Fact]
    public void Parses_height_and_node_centres()
    {
        var layout = Assert.Single(Parse(FirstGraph));

        Assert.Equal(234, layout.Height);
        Assert.Equal(2, layout.Nodes.Count);
        Assert.Equal(new GraphvizPoint(227, 184), layout.Nodes["b0"]);
        Assert.Equal(new GraphvizPoint(113.5, 50), layout.Nodes["b1"]);
    }

    [Fact]
    public void Parses_several_concatenated_documents_in_order()
    {
        var layouts = Parse(FirstGraph + "\n" + SecondGraph + SecondGraph);

        Assert.Equal(3, layouts.Count);
        Assert.Equal(234, layouts[0].Height);
        Assert.Equal(72.5, layouts[1].Height);
        Assert.Equal(new GraphvizPoint(50.125, 36.25), layouts[1].Nodes["b0"]);
        Assert.Equal(72.5, layouts[2].Height);
    }

    [Fact]
    public void Empty_output_gives_no_layouts()
    {
        Assert.Empty(Parse(""));
        Assert.Empty(Parse("  \n "));
    }

    [Fact]
    public void Missing_or_malformed_bounding_box_gives_NaN_height()
    {
        var layouts = Parse("""
            {"objects":[{"name":"b0","pos":"1,2"}]}
            {"bb":"0,0,10","objects":[]}
            {"bb":"0,0,10,abc","objects":[]}
            """);

        Assert.Equal(3, layouts.Count);
        Assert.All(layouts, x => Assert.True(double.IsNaN(x.Height)));
        Assert.Equal(new GraphvizPoint(1, 2), layouts[0].Nodes["b0"]);
    }

    [Fact]
    public void Objects_without_name_or_position_are_skipped()
    {
        var layout = Assert.Single(Parse("""
            {"bb":"0,0,10,20","objects":[
              {"name":"cluster_x","nodes":[1,2]},
              {"pos":"1,2"},
              {"name":"b1","pos":"5"},
              {"name":"b2","pos":"3.5,4.5"}
            ]}
            """));

        Assert.Equal(["b2"], layout.Nodes.Keys);
    }

    [Fact]
    public void Graph_without_objects_has_no_nodes()
    {
        var layout = Assert.Single(Parse("""{"bb":"0,0,10,20"}"""));

        Assert.Equal(20, layout.Height);
        Assert.Empty(layout.Nodes);
    }

    [Fact]
    public void Coordinates_are_parsed_with_invariant_culture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ru-RU");

            var layout = Assert.Single(Parse("""{"bb":"0,0,10,20.5","objects":[{"name":"b0","pos":"1.25,2.75"}]}"""));

            Assert.Equal(20.5, layout.Height);
            Assert.Equal(new GraphvizPoint(1.25, 2.75), layout.Nodes["b0"]);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Truncated_output_throws_a_json_exception()
    {
        Assert.ThrowsAny<JsonException>(() => Parse("""{"bb":"0,0,10,20","objects":[{"name":"""));
    }

    private static List<GraphvizLayout> Parse(string output)
    {
        using var reader = new StringReader(output);
        return GraphvizService.Parse(reader);
    }
}

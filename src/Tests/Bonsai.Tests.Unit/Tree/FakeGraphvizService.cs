using System.Globalization;
using System.Text.RegularExpressions;
using Bonsai.Code.Services.Graphviz;

namespace Bonsai.Tests.Unit.Tree;

/// <summary>
/// A deterministic stand-in for "dot": reads the node widths and edges of the DOT source produced by
/// TreeLayoutEngine and places the nodes on ranks (longest path from a root), left to right in declaration
/// order. Like dot, the result depends on the declaration order, so the engine's shuffled search has
/// something to choose from. Coordinates are in points with the origin at the bottom left.
/// </summary>
public sealed partial class FakeGraphvizService : IGraphvizService
{
    private const double RankHeight = 126; // card height (100 pt) plus a rank gap
    private const double NodeGap = 40;

    private readonly object _lock = new();

    /// <summary>
    /// Number of RenderAsync calls.
    /// </summary>
    public int Calls { get; private set; }

    /// <summary>
    /// Every DOT source received, in order.
    /// </summary>
    public List<string> Sources { get; } = [];

    public Task<IReadOnlyList<GraphvizLayout>> RenderAsync(IReadOnlyList<string> sources, CancellationToken token)
    {
        lock (_lock)
        {
            Calls++;
            Sources.AddRange(sources);
        }

        IReadOnlyList<GraphvizLayout> result = sources.Select(Layout).ToList();
        return Task.FromResult(result);
    }

    private static GraphvizLayout Layout(string dot)
    {
        var nodes = NodeRegex().Matches(dot)
                               .Select(m => (Name: m.Groups["name"].Value, Width: double.Parse(m.Groups["width"].Value, CultureInfo.InvariantCulture) * 72))
                               .ToList();

        var edges = EdgeRegex().Matches(dot)
                               .Select(m => (From: m.Groups["from"].Value, To: m.Groups["to"].Value))
                               .ToList();

        // rank = longest path from any root
        var rank = nodes.ToDictionary(x => x.Name, _ => 0);
        for (var pass = 0; pass < nodes.Count; pass++)
        {
            var changed = false;
            foreach (var (from, to) in edges)
            {
                if (rank[to] < rank[from] + 1)
                {
                    rank[to] = rank[from] + 1;
                    changed = true;
                }
            }

            if (!changed)
                break;
        }

        var maxRank = rank.Count == 0 ? 0 : rank.Values.Max();
        var height = (maxRank + 1) * RankHeight;
        var cursor = new Dictionary<int, double>();
        var points = new Dictionary<string, GraphvizPoint>();

        foreach (var (name, width) in nodes)
        {
            var r = rank[name];
            var left = cursor.GetValueOrDefault(r);
            points[name] = new GraphvizPoint(left + width / 2, height - (r * RankHeight + RankHeight / 2));
            cursor[r] = left + width + NodeGap;
        }

        return new GraphvizLayout { Height = height, Nodes = points };
    }

    [GeneratedRegex("""^\s*(?<name>b\d+) \[width="(?<width>[^"]+)"\];""", RegexOptions.Multiline)]
    private static partial Regex NodeRegex();

    [GeneratedRegex(@"^\s*(?<from>b\d+) -> (?<to>b\d+);", RegexOptions.Multiline)]
    private static partial Regex EdgeRegex();
}

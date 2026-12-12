using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;

namespace War.Orchestration;

/// <summary>
/// The F10 rows and console commands for play-testing (docs/war-orchestration.md "Debug tools"). They read the view a serial step made and queue
/// commands, never touching the running world. A node is named by its id or name; an empty name is the node nearest the camera.
/// </summary>
public sealed class DebugTools(WarContext war)
{
    /// <summary>
    /// Lines <c>wo-nodes</c> prints at most.
    /// </summary>
    public const int ListLimit = 40;

    /// <summary>
    /// Adds the rows and commands.
    /// </summary>
    public void Register(ModContext context)
    {
        context.AddDebugCommand("War Orchestration: node stock", d => Stock(d.Field, d.Target), hasField: true);
        context.AddDebugCommand("War Orchestration: field node squads", d => Field(d.Field, d.Target, null, d.Tick, d.Enqueue), hasField: true);
        context.AddDebugCommand("War Orchestration: recall node squads", d => Recall(d.Field, d.Target, d.Tick, d.Enqueue), hasField: true);
        context.AddConsoleCommand("wo-nodes", "wo-nodes [filter]", "War Orchestration: nodes with squad stock, most points first",
            c => war.View.NodeList(Words(c.Arguments), ListLimit));
        context.AddConsoleCommand("wo-stock", "wo-stock [node]", "War Orchestration: a node's stock by squad type and tier (nearest node if none)",
            c => Stock(Words(c.Arguments), c.Target));
        context.AddConsoleCommand("wo-field", "wo-field [node] [type=<squad type id>]",
            "War Orchestration: spawn a node's ready stock as platoons held at the node", c => FieldCommand(c));
        context.AddConsoleCommand("wo-recall", "wo-recall [node|all]", "War Orchestration: take a node's fielded squads out of the world",
            c => Recall(Words(c.Arguments), c.Target, c.Tick, c.Enqueue));
    }

    /// <summary>
    /// A node's stock and the last command's outcome.
    /// </summary>
    public string Stock(string? query, Vector3 camera)
    {
        var view = war.View;
        var (row, why) = view.Resolve(query, camera);
        if (row is null) return why!;

        return view.Detail(row) + $"\nLast: {view.LastAction}";
    }

    /// <summary>
    /// Queues fielding a node's stock (of <paramref name="squadType"/> alone when set).
    /// </summary>
    public string Field(string? query, Vector3 camera, string? squadType, long tick, Action<SimCommand> enqueue)
    {
        var (row, why) = war.View.Resolve(query, camera);
        if (row is null) return why!;
        if (row.Position is null) return $"{WarView.Label(row)} has no placed town: nothing to field.";

        enqueue(new FieldNodeCommand(row.Node.Id, squadType) { Tick = tick });
        return $"Fielding {WarView.Label(row)}: {row.Stock.Ready} ready, {row.FieldedPeople} already fielded. wo-stock shows the outcome.";
    }

    /// <summary>
    /// Queues recalling a node's fielded squads; <c>all</c> recalls every node's.
    /// </summary>
    public string Recall(string? query, Vector3 camera, long tick, Action<SimCommand> enqueue)
    {
        if (string.Equals(query?.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            enqueue(new RecallNodeCommand(null) { Tick = tick });
            return "Recalling every fielded squad.";
        }

        var (row, why) = war.View.Resolve(query, camera);
        if (row is null) return why!;

        enqueue(new RecallNodeCommand(row.Node.Id) { Tick = tick });
        return $"Recalling {row.FieldedSquads} squads at {WarView.Label(row)}.";
    }

    /// <summary>
    /// <c>wo-field</c>: the words are the node, with an optional <c>type=&lt;id&gt;</c> anywhere among them.
    /// </summary>
    string FieldCommand(ConsoleCommandContext c)
    {
        var (node, type) = SplitType(c.Arguments);
        return Field(node, c.Target, type, c.Tick, c.Enqueue);
    }

    /// <summary>
    /// The words without a <c>type=&lt;id&gt;</c> word, and that id (null without one).
    /// </summary>
    public static (string Node, string? Type) SplitType(IReadOnlyList<string> words)
    {
        const string prefix = "type=";
        string? type = words.LastOrDefault(w => w.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))?[prefix.Length..];
        var rest = words.Where(w => !w.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        return (Words(rest), string.IsNullOrEmpty(type) ? null : type);
    }

    /// <summary>
    /// The words joined back into one name (town names hold spaces).
    /// </summary>
    static string Words(IReadOnlyList<string> words) => string.Join(' ', words);
}

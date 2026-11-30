using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Shared;

/// <summary>One row of a question set in <c>data/questions</c>.</summary>
/// <remarks>Text fields hold JSON strings only; a missing field or a value of another type reads as null, or as empty for <see cref="Query"/> and <see cref="Family"/>.</remarks>
public sealed class Question
{
    internal Question(JsonElement row)
    {
        Row = PythonValues.ToObject(row);
        var name = PythonValues.Get(row, "name");
        var id = PythonValues.Get(row, "id");
        Id = PythonValues.IsTruthy(name) ? PythonValues.Text(name)! : PythonValues.IsTruthy(id) ? PythonValues.Text(id)! : "";
        Query = PythonValues.String(PythonValues.Get(row, "query")) ?? "";
        HasTextQuery = PythonValues.Get(row, "query")?.ValueKind == JsonValueKind.String;
        Family = PythonValues.String(PythonValues.Get(row, "family")) ?? "";
        Level = PythonValues.String(PythonValues.Get(row, "level"));
        Category = PythonValues.String(PythonValues.Get(row, "category"));
        Split = PythonValues.String(PythonValues.Get(row, "split"));
        Practice = PythonValues.Get(row, "practice")?.ValueKind == JsonValueKind.True;
        ExpectedBehavior = PythonValues.String(PythonValues.Get(row, "expected_behavior"));
    }

    /// <summary>The row's <c>name</c> (exploring and testing) or <c>id</c> (training), or empty when it has neither.</summary>
    public string Id { get; }

    /// <summary>The question text sent to the agent.</summary>
    public string Query { get; }

    /// <summary>The scenario the question belongs to, such as <c>paris</c> or <c>rec-002</c>.</summary>
    public string Family { get; }

    /// <summary><c>easy</c>, <c>medium</c>, or <c>hard</c> (exploring and testing).</summary>
    public string? Level { get; }

    /// <summary>The fine-tuning review category (training).</summary>
    public string? Category { get; }

    /// <summary><c>train</c> or <c>validation</c> (training).</summary>
    public string? Split { get; }

    /// <summary>True for the optimizer's practice questions, the first twelve exploring rows.</summary>
    public bool Practice { get; }

    /// <summary>What a good answer does (exploring and testing).</summary>
    public string? ExpectedBehavior { get; }

    /// <summary>The level, or else the category: how results are grouped in reports.</summary>
    public string? Group => string.IsNullOrEmpty(Level) ? Category : Level;

    /// <summary>A copy of the whole row as read from the file.</summary>
    public JsonObject Row { get; }

    /// <summary>True when the row's <c>query</c> is a JSON string, even an empty one.</summary>
    internal bool HasTextQuery { get; }
}

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// The generation of tools an agent version runs with, chosen when the version is deployed (<c>CONTOSO_TOOLSET</c>).
/// Every generation shares the policy engine, its bypass detection, and the dry-run booking's re-check of cost and
/// policy evidence; the fixed tools add what the traces showed was missing.
/// </summary>
public enum Toolset
{
    /// <summary>
    /// Toolset 1, the tools v1 starts with: no connection check, itinerary estimates of one hotel night and one car day,
    /// and catalog amounts without a currency.
    /// </summary>
    Original = 1,

    /// <summary>
    /// Toolset 2, the fixed tools: <c>check_connection</c>, hotel nights and car days in <c>prepare_itinerary</c>, notes
    /// on what a dry run did not check, and a currency on every catalog amount.
    /// </summary>
    Fixed = 2,
}

/// <summary>Reads the <c>CONTOSO_TOOLSET</c> value.</summary>
public static class Toolsets
{
    /// <summary>The environment variable that selects the toolset of a deployed version.</summary>
    public const string Variable = "CONTOSO_TOOLSET";

    /// <summary>Parses <c>1</c> or <c>2</c>; an unset or empty value is toolset 1.</summary>
    /// <exception cref="InvalidOperationException">Any other value.</exception>
    public static Toolset Parse(string? value) => value?.Trim() switch
    {
        null or "" or "1" => Toolset.Original,
        "2" => Toolset.Fixed,
        _ => throw new InvalidOperationException($"{Variable} must be 1 or 2; got '{value}'."),
    };
}

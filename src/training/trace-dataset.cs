#!/usr/bin/env dotnet
#:package System.CommandLine
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include ../scripts/_common/ConsoleOutput.cs
#:include PythonSemantics.cs
#:include TraceDataset.cs

// Transforms reviewed Foundry traces into deterministic SFT datasets; the .NET port of src/training/trace_dataset.py.
// scripts/09-fine-tune.sh and .ps1 run it from the repository root:
//   dotnet run --file src/training/trace-dataset.cs -- transform --raw <file> --holdout <file> [--questions <file>]
//       --candidates <file> --review <file>
//   dotnet run --file src/training/trace-dataset.cs -- curate --candidates <file> --review <file> --holdout <file>
//       --scope <file> --instructions <file> [--teacher-version <version>] [--teacher-model <model>] [--toolset 1|2]
//       --train <file> --validation <file> --provenance <file>
// Like the Python script, it prints counts and paths to stdout; curate then prints the SHA-256 of the three files it
// wrote, as sha256sum did in the old bash step. A broken review rule or file prints its error to stderr and exits with
// 1; usage errors exit with 2, as argparse did. The logic lives in TraceDataset.cs.
using System.CommandLine;
using System.Security.Cryptography;
using ContosoTravel.Agent.Tools;
using ContosoTravel.Scripts;
using ContosoTravel.Training;

var root = new RootCommand("Transform reviewed Foundry traces into deterministic SFT datasets.") { TransformCommand(), CurateCommand() };

return await ConsoleOutput.RunAsync(async cancellationToken =>
{
    var parseResult = root.Parse(args);
    if (parseResult.Errors.Count > 0)
    {
        await parseResult.InvokeAsync(new InvocationConfiguration { Output = Console.Error }, cancellationToken);
        return 2;
    }

    // ConsoleOutput.RunAsync handles failures and Ctrl+C, so System.CommandLine does neither.
    return await parseResult.InvokeAsync(
        new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
        cancellationToken);
});

static Command TransformCommand()
{
    var raw = TextOption("--raw");
    var holdout = TextOption("--holdout");
    var questions = TextOption("--questions", "Keep only traces for these training questions.", required: false);
    var candidates = TextOption("--candidates");
    var review = TextOption("--review");
    var command = new Command("transform") { raw, holdout, questions, candidates, review };
    command.SetAction(result =>
    {
        var rows = TraceDataset.Transform(result.GetRequiredValue(raw), result.GetRequiredValue(holdout), result.GetValue(questions));
        TraceDataset.WriteJsonLines(result.GetRequiredValue(candidates), rows);
        TraceDataset.WriteJsonLines(result.GetRequiredValue(review), TraceDataset.ReviewTemplate(rows));
        Console.WriteLine($"Trace candidates: {rows.Count}");
        Console.WriteLine($"Candidates: {result.GetRequiredValue(candidates)}");
        Console.WriteLine($"Review file: {result.GetRequiredValue(review)}");
        return 0;
    });
    return command;
}

static Command CurateCommand()
{
    var candidates = TextOption("--candidates");
    var review = TextOption("--review");
    var holdout = TextOption("--holdout");
    var scope = TextOption("--scope");
    var instructions = TextOption("--instructions");
    var teacherVersion = TextOption("--teacher-version", "Agent version that wrote the answers (defaults to the review rules).", required: false);
    var teacherModel = TextOption("--teacher-model", "Model behind the teacher version (defaults to the review rules).", required: false);
    var toolset = TextOption("--toolset", "The teacher version's toolset, 1 or 2 (default 1); the rows describe its tools.", required: false);
    var train = TextOption("--train");
    var validation = TextOption("--validation");
    var provenance = TextOption("--provenance");
    var command = new Command("curate") { candidates, review, holdout, scope, instructions, teacherVersion, teacherModel, toolset, train, validation, provenance };
    command.SetAction(result =>
    {
        var dataset = TraceDataset.Curate(
            result.GetRequiredValue(candidates),
            result.GetRequiredValue(review),
            result.GetRequiredValue(holdout),
            result.GetRequiredValue(scope),
            result.GetRequiredValue(instructions),
            result.GetValue(teacherVersion),
            result.GetValue(teacherModel),
            ToolSchemas.ForFineTuning(ContosoTools.Create(FixtureStore.Default, Toolsets.Parse(result.GetValue(toolset)))));
        TraceDataset.WriteJsonLines(result.GetRequiredValue(train), dataset.Train);
        TraceDataset.WriteJsonLines(result.GetRequiredValue(validation), dataset.Validation);
        TraceDataset.WriteJson(result.GetRequiredValue(provenance), dataset.Provenance);
        Console.WriteLine($"Training examples: {dataset.Train.Count}");
        Console.WriteLine($"Validation examples: {dataset.Validation.Count}");
        Console.WriteLine($"Examples with tool calls: {(int)dataset.Provenance["tool_call_examples"]!}");
        Console.WriteLine("Testing-question overlap: 0");
        Console.WriteLine($"Provenance: {result.GetRequiredValue(provenance)}");
        foreach (var file in (string[])[result.GetRequiredValue(train), result.GetRequiredValue(validation), result.GetRequiredValue(provenance)])
        {
            Console.WriteLine($"{Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))}  {file}");
        }

        return 0;
    });
    return command;
}

static Option<string> TextOption(string name, string? description = null, bool required = true) =>
    new(name) { Description = description, Required = required };

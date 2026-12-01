#!/usr/bin/env dotnet
#:package System.CommandLine
#:package YamlDotNet
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs
#:include _lib/ResultQuery.cs
#:include _lib/PyYaml.cs
#:include _lib/AgentConfigFolder.cs
#:include _lib/OptimizeRequest.cs

// Writes the Agent Optimizer request for one agent version: the port of the heredoc Python in
// scripts/10-optimize.sh submit. Reads src/agent/eval.yaml (agent name, evaluators, optimizer and eval models,
// max_candidates), the version's config folder (its instructions are the starting system prompt), and the 24 practice
// questions of data/questions/exploring.jsonl (never the testing set). Writes src/agent/.eval-practice/request.yaml
// exactly as yaml.safe_dump(request, sort_keys=False) did, and practice.jsonl as json.dumps lines. Calls no service.
//
//   dotnet run --file src/scripts/optimize-request.cs -- --version 3 --model gpt-5.4 --config baseline
//
// Then: (cd src/agent && azd ai agent optimize --agent contoso-travel --config .eval-practice/request.yaml --no-wait --no-prompt)
// stdout: one JSON line {"request_file", "practice_file", "display_name", "version", "model", "config", "practice_rows"},
// or the --query fields as text lines. Exit codes: 0 written, 1 bad inputs (not 24 practice questions, empty
// instructions, missing settings or config folder), 2 bad arguments.
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools.Optimization;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;

var versionOption = new Option<string>("--version") { Description = "The agent version to optimize.", HelpName = "number", Required = true };
var modelOption = new Option<string>("--model") { Description = "The model deployment that version uses.", HelpName = "deployment", Required = true };
var configOption = new Option<string>("--config") { Description = "The version's folder under src/agent/.agent_configs.", HelpName = "name", Required = true };
var queryOption = new Option<string>("--query") { Description = ResultQuery.Description, HelpName = "fields" };
var rootOption = new Option<DirectoryInfo>("--root")
{
    Description = "Repository root to read from and write .eval-practice under (default: this repository).",
    HelpName = "dir",
};
var command = new RootCommand(
    "Writes src/agent/.eval-practice/request.yaml, the Agent Optimizer request for one agent version, from the 24 "
    + "practice questions. Calls no service.");
foreach (var builtIn in command.Options.OfType<VersionOption>().ToList())
{
    command.Options.Remove(builtIn); // --version is the agent version here.
}

command.Options.Add(versionOption);
command.Options.Add(modelOption);
command.Options.Add(configOption);
command.Options.Add(queryOption);
command.Options.Add(rootOption);
command.SetAction(parseResult => OptimizeRequestApp.Run(
    parseResult.GetValue(versionOption)!,
    parseResult.GetValue(modelOption)!,
    parseResult.GetValue(configOption)!,
    parseResult.GetValue(queryOption),
    parseResult.GetValue(rootOption)?.FullName ?? RepositoryPaths.FindRoot()));

var parsed = command.Parse(args);
if (parsed.Action is ParseErrorAction)
{
    foreach (var error in parsed.Errors)
    {
        ConsoleOutput.Error(error.Message);
    }

    Console.Error.WriteLine("Run with --help to see the options.");
    return 2;
}

return await ConsoleOutput.RunAsync(cancellationToken => parsed.InvokeAsync(
    new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
    cancellationToken));

internal static class OptimizeRequestApp
{
    public static int Run(string version, string model, string config, string? query, string root)
    {
        var settings = PyYaml.Load(AgentConfigurationLoader.ReadText(Path.Combine(root, "src", "agent", "eval.yaml"))) as JsonObject
            ?? throw new ScriptException("src/agent/eval.yaml is not a YAML mapping.");
        var folder = AgentConfigFolder.FolderOf(AgentConfigFolder.Root(root), config);
        if (!Directory.Exists(folder))
        {
            throw new ScriptException($"Config folder src/agent/.agent_configs/{config} does not exist.");
        }

        var instructionFile = Path.GetFullPath(Path.Combine(folder, AgentConfigFolder.InstructionName(AgentConfigFolder.Metadata(folder))));
        if (!File.Exists(instructionFile))
        {
            throw new ScriptException($"The instruction file of {config} does not exist: {instructionFile}");
        }

        var practice = OptimizeRequest.PracticeRows(File.ReadAllText(Path.Combine(root, "data", "questions", "exploring.jsonl"), Encoding.UTF8));
        var request = OptimizeRequest.Build(settings, version, model, AgentConfigurationLoader.ReadText(instructionFile), practice);

        var practiceDirectory = Path.Combine(root, "src", "agent", ".eval-practice");
        Directory.CreateDirectory(practiceDirectory);
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var practiceFile = Path.Combine(practiceDirectory, "practice.jsonl");
        var requestFile = Path.Combine(practiceDirectory, "request.yaml");
        File.WriteAllText(practiceFile, OptimizeRequest.PracticeJsonLines(practice), utf8);
        File.WriteAllText(requestFile, PyYaml.Dump(request), utf8);

        if (query is null)
        {
            ConsoleOutput.Info($"Wrote the optimizer request for contoso-travel version {version} ({model}, config {config}): {requestFile}");
        }

        ResultQuery.Write(
            new JsonObject
            {
                ["request_file"] = requestFile,
                ["practice_file"] = practiceFile,
                ["display_name"] = OptimizeRequest.DisplayName,
                ["version"] = version,
                ["model"] = model,
                ["config"] = config,
                ["practice_rows"] = practice.Count,
            },
            query);
        return 0;
    }
}

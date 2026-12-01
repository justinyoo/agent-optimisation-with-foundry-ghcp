#!/usr/bin/env dotnet
#:package System.CommandLine
#:package YamlDotNet
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _lib/ResultQuery.cs
#:include _lib/VersionLabels.cs
#:include _lib/PyYaml.cs
#:include _lib/AgentConfigFolder.cs

// Answers the questions the session scripts used heredoc Python and yaml for: what a version label recorded in the azd
// environment (CONTOSO_VERSION_<KEY>, CONTOSO_MODEL_<KEY>, CONTOSO_CONFIG_<KEY>, CONTOSO_TOOLSET_<KEY>), and what an
// src/agent/.agent_configs/<name> folder deploys (model, instruction file, and the instruction SHA the agent logs, which
// deployments record as CONTOSO_INSTRUCTION_SHA). Read-only.
//
//   dotnet run --file src/scripts/config-info.cs -- label v3 [--query version,model,config,toolset]
//   dotnet run --file src/scripts/config-info.cs -- config baseline [--query instruction_sha]
//
// stdout: one JSON line, or with --query the named fields as text lines (in order, empty when unset) for bash.
// label: {"label", "key", "version_variable", "model_variable", "config_variable", "toolset_variable", "version",
// "model", "config", "toolset", "built", "config_exists", "instruction_name", "instruction_file", "instruction_sha"};
// toolset is the recorded 1 or 2, and 1 for a built label that recorded none (versions built before toolsets). It
// reads the azd environment only for the fields it needs (--query key needs none). config: {"config", "folder",
// "exists", "model", "instruction_name", "instruction_file", "instruction_sha"}. A missing folder is an answer (exists
// false).
// Exit codes: 0 answered, 1 unreadable metadata.yaml, 2 unknown label, bad name or arguments, or no azd environment,
// 6 a folder without instructions.
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;

var labelArgument = new Argument<string>("label") { Description = string.Join(", ", VersionLabels.All) + "." };
var labelQuery = new Option<string>("--query") { Description = ResultQuery.Description, HelpName = "fields" };
var labelCommand = new Command("label", "What the azd environment recorded for a version label, and its config folder.")
{
    labelArgument,
    labelQuery,
};
labelCommand.SetAction(parseResult => ConfigInfo.Label(parseResult.GetValue(labelArgument)!, parseResult.GetValue(labelQuery)));

var configArgument = new Argument<string>("name") { Description = "A folder under src/agent/.agent_configs." };
var configQuery = new Option<string>("--query") { Description = ResultQuery.Description, HelpName = "fields" };
var configCommand = new Command("config", "What an src/agent/.agent_configs folder deploys: model, instruction file, instruction SHA.")
{
    configArgument,
    configQuery,
};
configCommand.SetAction(parseResult => ConfigInfo.Config(parseResult.GetValue(configArgument)!, parseResult.GetValue(configQuery)));

var command = new RootCommand("Reports recorded version labels and agent configuration folders. Read-only.")
{
    labelCommand,
    configCommand,
};

var parsed = command.Parse(args);
if (parsed.Action is ParseErrorAction)
{
    foreach (var error in parsed.Errors)
    {
        ConsoleOutput.Error(error.Message);
    }

    Console.Error.WriteLine("Run with --help to see the commands and options.");
    return 2;
}

return await ConsoleOutput.RunAsync(cancellationToken => parsed.InvokeAsync(
    new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
    cancellationToken));

internal static class ConfigInfo
{
    private static readonly string[] EnvironmentFields = ["version", "model", "config", "toolset", "built"];
    private static readonly string[] FolderFields = ["config_exists", "instruction_name", "instruction_file", "instruction_sha"];

    public static int Label(string label, string? query)
    {
        var key = VersionLabels.Key(label);
        var result = new JsonObject
        {
            ["label"] = label,
            ["key"] = key,
            ["version_variable"] = VersionLabels.VersionVariable(label),
            ["model_variable"] = VersionLabels.ModelVariable(label),
            ["config_variable"] = VersionLabels.ConfigVariable(label),
            ["toolset_variable"] = VersionLabels.ToolsetVariable(label),
        };
        foreach (var field in EnvironmentFields.Concat(FolderFields))
        {
            result[field] = null;
        }

        var fields = query?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (fields is null || fields.Intersect(EnvironmentFields.Concat(FolderFields)).Any())
        {
            // azd hooks get every value as an environment variable (and AZURE_ENV_NAME), so they work from any folder.
            var environment = AzdEnv.Current;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AZURE_ENV_NAME")))
            {
                environment.EnsureLoaded();
            }

            var version = environment.TryGet(VersionLabels.VersionVariable(label));
            var config = environment.TryGet(VersionLabels.ConfigVariable(label));
            result["version"] = version;
            result["model"] = environment.TryGet(VersionLabels.ModelVariable(label));
            result["config"] = config;
            result["toolset"] = environment.TryGet(VersionLabels.ToolsetVariable(label)) ?? (version is null ? null : "1");
            result["built"] = version is not null;
            if (config is not null && (fields is null || fields.Intersect(FolderFields).Any()))
            {
                var info = AgentConfigFolder.Describe(AgentConfigFolder.Root(RepositoryPaths.FindRoot()), config);
                result["config_exists"] = info.Exists;
                result["instruction_name"] = info.InstructionName;
                result["instruction_file"] = info.InstructionFile;
                result["instruction_sha"] = info.InstructionSha;
            }

            if (query is null)
            {
                ConsoleOutput.Info(version is null
                    ? $"{label} has not been built yet in {environment.Name ?? Environment.GetEnvironmentVariable("AZURE_ENV_NAME")}."
                    : $"{label} is contoso-travel version {version} ({result["model"]}, config {config}, toolset {result["toolset"]}).");
            }
        }

        ResultQuery.Write(result, query);
        return 0;
    }

    public static int Config(string name, string? query)
    {
        var info = AgentConfigFolder.Describe(AgentConfigFolder.Root(RepositoryPaths.FindRoot()), name);
        if (query is null)
        {
            ConsoleOutput.Info(info.Exists
                ? $"{name}: model {info.Model ?? "(not set)"}, instructions {info.InstructionName}, instruction SHA {info.InstructionSha![..12]}."
                : $"{name} does not exist in src/agent/.agent_configs.");
        }

        ResultQuery.Write(
            new JsonObject
            {
                ["config"] = info.Name,
                ["folder"] = info.Folder,
                ["exists"] = info.Exists,
                ["model"] = info.Model,
                ["instruction_name"] = info.InstructionName,
                ["instruction_file"] = info.InstructionFile,
                ["instruction_sha"] = info.InstructionSha,
            },
            query);
        return 0;
    }
}

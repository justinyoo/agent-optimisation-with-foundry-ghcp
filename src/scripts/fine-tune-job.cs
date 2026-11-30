#!/usr/bin/env dotnet
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs
#:include _lib/ResultQuery.cs
#:include _lib/FineTuneJobs.cs

// Reads saved `azd ai finetuning jobs show|list --output json` output for scripts/09-fine-tune: the job's status
// (submit reuses a running job, deploy needs "succeeded") and the ID of the job submitted with a suffix. Replaces the
// sed and jq calls of 09-fine-tune.sh; the shell still runs azd and saves its output. Offline and read-only.
//
//   dotnet run --file src/scripts/fine-tune-job.cs -- status <file> [--save job-status.json] [--query status]
//   dotnet run --file src/scripts/fine-tune-job.cs -- find <file> --suffix contoso-student-v1 [--query job_id]
//
// stdout: one JSON line ({"file", "status"} or {"file", "suffix", "job_id"}; null when not found), or the --query
// fields as text lines. Exit codes: 0 read, 1 the file holds no JSON, 2 bad arguments.
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;

var statusFile = new Argument<FileInfo>("file") { Description = "Saved output of azd ai finetuning jobs show --output json." };
var saveOption = new Option<FileInfo>("--save") { Description = "Also write the JSON part of the output to this file.", HelpName = "file" };
var statusQuery = new Option<string>("--query") { Description = ResultQuery.Description, HelpName = "fields" };
var statusCommand = new Command("status", "The first status in a job's details, lowercased (as jq '.. | objects | .status' did).")
{
    statusFile,
    saveOption,
    statusQuery,
};
statusCommand.SetAction(parseResult => FineTuneJob.Status(parseResult.GetValue(statusFile)!, parseResult.GetValue(saveOption), parseResult.GetValue(statusQuery)));

var listFile = new Argument<FileInfo>("file") { Description = "Saved output of azd ai finetuning jobs list --output json." };
var suffixOption = new Option<string>("--suffix") { Description = "The suffix the job was submitted with.", HelpName = "suffix", Required = true };
var findQuery = new Option<string>("--query") { Description = ResultQuery.Description, HelpName = "fields" };
var findCommand = new Command("find", "The ID of the first job with this suffix.") { listFile, suffixOption, findQuery };
findCommand.SetAction(parseResult => FineTuneJob.Find(parseResult.GetValue(listFile)!, parseResult.GetValue(suffixOption)!, parseResult.GetValue(findQuery)));

var command = new RootCommand("Reads saved azd ai finetuning job output for scripts/09-fine-tune. Offline and read-only.")
{
    statusCommand,
    findCommand,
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

internal static class FineTuneJob
{
    public static int Status(FileInfo file, FileInfo? save, string? query)
    {
        var document = Read(file);
        if (save is not null)
        {
            Directory.CreateDirectory(save.DirectoryName!);
            File.WriteAllText(save.FullName, document.ToJsonString(ContosoJson.Indented) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        ResultQuery.Write(new JsonObject { ["file"] = file.FullName, ["status"] = FineTuneJobs.Status(document) }, query);
        return 0;
    }

    public static int Find(FileInfo file, string suffix, string? query)
    {
        ResultQuery.Write(new JsonObject { ["file"] = file.FullName, ["suffix"] = suffix, ["job_id"] = FineTuneJobs.JobId(Read(file), suffix) }, query);
        return 0;
    }

    private static JsonNode Read(FileInfo file) =>
        FineTuneJobs.ParseOutput(File.Exists(file.FullName) ? File.ReadAllText(file.FullName, Encoding.UTF8) : throw new ScriptException($"{file.FullName} does not exist."))
        ?? throw new ScriptException($"The fine-tuning output did not contain valid JSON; inspect {file.FullName}.");
}

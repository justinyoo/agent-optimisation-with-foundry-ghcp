#!/usr/bin/env dotnet
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs

// Checks the three question sets in data/questions: sizes, levels, practice questions, no question shared between
// sets, no testing scenario in exploring or training, and portal prompts in data/portal-prompts.json that match their
// exploring questions. Read-only. A port of questions.py: the set summary goes to stdout and exits 0, the problems go
// to stderr under "Question sets are not ready:" and exit 1, and bad arguments exit 2. The checks and their messages
// live in ContosoTravel.Shared.QuestionSets.
//
//   dotnet run --file src/scripts/validate-questions.cs
//   dotnet run --file src/scripts/validate-questions.cs -- --root <repository copy>
using System.CommandLine;
using System.CommandLine.Invocation;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;

var rootOption = new Option<DirectoryInfo>("--root")
{
    Description = "Repository root whose data/ folder is checked (default: this repository).",
    HelpName = "dir",
};
var command = new RootCommand(
    "Checks the exploring, training, and testing question sets in data/questions and the portal prompts in "
    + "data/portal-prompts.json. Read-only; exits 1 when the sets are not ready.")
{
    rootOption,
};
command.SetAction(parseResult =>
{
    var root = parseResult.GetValue(rootOption)?.FullName ?? RepositoryPaths.FindRoot();
    var problems = QuestionSets.Validate(root);
    if (problems.Count > 0)
    {
        Console.Error.WriteLine("Question sets are not ready:");
        foreach (var problem in problems)
        {
            Console.Error.WriteLine($"- {problem}");
        }

        return 1;
    }

    foreach (var line in QuestionSets.Load(root).Describe())
    {
        Console.WriteLine(line);
    }

    Console.WriteLine("Question sets: ready (no repeats, no testing scenarios in exploring or training)");
    return 0;
});

return await ConsoleOutput.RunAsync(async cancellationToken =>
{
    var parseResult = command.Parse(args);
    if (parseResult.Action is ParseErrorAction)
    {
        // Bad arguments print their errors and the help to stderr and exit with 2.
        await parseResult.InvokeAsync(new InvocationConfiguration { Output = Console.Error }, cancellationToken);
        return 2;
    }

    // ConsoleOutput.RunAsync handles failures and Ctrl+C, so System.CommandLine does neither.
    return await parseResult.InvokeAsync(
        new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
        cancellationToken);
});

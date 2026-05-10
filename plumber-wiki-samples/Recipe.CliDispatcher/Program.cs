using MyTool;

var rawArgs = Environment.GetCommandLineArgs();
var command = rawArgs.Length > 1 ? rawArgs[1] : "help";
var commandArgs = rawArgs.Length > 2 ? rawArgs[2..] : [];

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

try
{
    return command switch
    {
        "sync" => await Pipelines.RunSyncAsync(commandArgs, cts.Token),
        "export" => await Pipelines.RunExportAsync(commandArgs, cts.Token),
        "cleanup" => await Pipelines.RunCleanupAsync(commandArgs, cts.Token),
        "help" or "--help" or "-h" => PrintHelp(),
        _ => UnknownCommand(command),
    };
}
catch (OperationCanceledException)
{
    await Console.Error.WriteLineAsync("canceled");
    return 130;
}

static int PrintHelp()
{
    Console.WriteLine("""
        usage: mytool <command> [options]

        commands:
          sync    [--since <iso-date>]   fetch records from the API and store locally
          export  [--out <path>]         write all records to a JSON file
          cleanup [--days <n>]           delete records older than N days
        """);
    return 0;
}

static int UnknownCommand(string command)
{
    Console.Error.WriteLine($"unknown command: {command}");
    return 64;
}


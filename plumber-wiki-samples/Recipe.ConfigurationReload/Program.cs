using ConfigReload;

// Sample addition (not in the wiki): the sample manages its own appsettings.json in a temp
// directory so the run is self-contained and repeatable. A real app ships appsettings.json as
// content and relies on the default base path — see the recipe. The deterministic reload below
// (rewrite the file, then Reload) stands in for an operator editing config under a live process.
var configDir = Directory.CreateTempSubdirectory("plumber-configreload-").FullName;
var configPath = Path.Combine(configDir, "appsettings.json");
await File.WriteAllTextAsync(configPath, """{ "Greeting": "Hello" }""");

// The owner's change trigger. Here it's a FileSystemWatcher on the config file — the same shape a
// Kubernetes ConfigMap volume mount uses. A real app might use SIGHUP, an admin endpoint, or a poll.
var reloaded = new TaskCompletionSource();
using var watcher = new FileSystemWatcher(configDir, "appsettings.json")
{
    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
    EnableRaisingEvents = true,
};
watcher.Changed += (_, _) => reloaded.TrySetResult();
watcher.Created += (_, _) => reloaded.TrySetResult();

using var handler = new ReloadableHandler(() => Pipeline.Build(args, configDir));

var first = await handler.InvokeAsync("Ada", CancellationToken.None);
await Console.Out.WriteLineAsync(first);                       // Hello, Ada!

// Simulate an operator changing configuration under the running process.
await File.WriteAllTextAsync(configPath, """{ "Greeting": "Hola" }""");

// Wait for our own trigger to fire, then rebuild + swap at this quiescent point (no request in
// flight). The timeout is a fallback so the demo never hangs on FileSystemWatcher timing.
_ = await Task.WhenAny(reloaded.Task, Task.Delay(TimeSpan.FromSeconds(3)));
handler.Reload();
await Console.Out.WriteLineAsync("configuration reloaded");

var second = await handler.InvokeAsync("Linus", CancellationToken.None);
await Console.Out.WriteLineAsync(second);                      // Hola, Linus!

Directory.Delete(configDir, recursive: true);

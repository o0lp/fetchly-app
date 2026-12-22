using Fetchly.App.Cli;
using Fetchly.App.Core;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, args) => { args.Cancel = true; cancellation.Cancel(); };
using var runner = new FetchlyTestRunner();
return await RunCommand.ExecuteAsync(args, runner, Console.Out, Console.Error, cancellation.Token);

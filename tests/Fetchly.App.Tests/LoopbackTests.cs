using System.Net;
using System.Net.Sockets;
using System.Text;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class LoopbackTests
{
    [TestMethod]
    public async Task DefaultRunnerUsesRealFetchlyTransportWithoutFollowingRedirects()
    {
        using var scope = TestLogs.BeginScope();
        await using var server = new LoopbackServer((url) =>
            $"HTTP/1.1 302 Found\r\nLocation: {url}other\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        using var runner = new FetchlyTestRunner();
        var result = await runner.RunAsync(new ApiTest
        {
            Url = server.Url + "redirect",
            ExpectedStatus = 302
        }, new Dictionary<string, string>());
        result.Passed.IsEqualTo(true);
        result.StatusCode!.Value.IsEqualTo(302);
        (await server.Request).ContainsText("GET /redirect HTTP/1.1");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task NamedChecksUseTheRealTransport()
    {
        using var scope = TestLogs.BeginScope();
        await using var server = new LoopbackServer(_ =>
            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 12\r\nConnection: close\r\n\r\n{\"ok\":false}");
        using var runner = new FetchlyTestRunner();
        var result = await runner.RunAsync(new ApiTest
        {
            Url = server.Url,
            Checks = [new ApiCheck { Name = "ok is false", Kind = "JSON equals", Path = "$.ok", Expected = "false" }]
        }, new Dictionary<string, string>());
        result.Passed.IsEqualTo(true);
        result.Checks.Last().Name.IsEqualTo("ok is false");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task DefaultRunnerRejectsOversizedResponseBeforeReadingItsBody()
    {
        using var scope = TestLogs.BeginScope();
        await using var server = new LoopbackServer(_ =>
            $"HTTP/1.1 200 OK\r\nContent-Length: {6 * 1024 * 1024}\r\nConnection: close\r\n\r\n");
        using var runner = new FetchlyTestRunner();
        var result = await runner.RunAsync(new ApiTest { Url = server.Url }, new Dictionary<string, string>());
        result.Passed.IsEqualTo(false);
        (result.Error is not null).IsEqualTo(true);
        result.Body.IsEqualTo("");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task CancelsAnInFlightSocketRequest()
    {
        using var scope = TestLogs.BeginScope();
        await using var server = new LoopbackServer(_ => null);
        using var runner = new FetchlyTestRunner();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var execution = runner.RunAsync(new ApiTest { Url = server.Url }, new Dictionary<string, string>(), cancellation.Token);
        await server.Request.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assertions.ThrowsAsync<OperationCanceledException>(() => execution, "Cancel actual socket request");
        scope.Log.ThrowIfFailed();
    }
}

internal sealed class LoopbackServer : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stopping = new();
    private readonly Task worker;
    private readonly TaskCompletionSource<string> request = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<string> Request => request.Task;
    public string Url { get; }

    public LoopbackServer(Func<string, string?> response)
    {
        listener.Start();
        Url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        worker = ServeAsync(response);
    }

    private async Task ServeAsync(Func<string, string?> response)
    {
        try
        {
            using var socket = await listener.AcceptTcpClientAsync(stopping.Token);
            await using var stream = socket.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var received = new StringBuilder();
            string? line;
            while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(stopping.Token)))
                received.AppendLine(line);
            request.TrySetResult(received.ToString());
            var content = response(Url);
            if (content is null) await Task.Delay(Timeout.InfiniteTimeSpan, stopping.Token);
            else await stream.WriteAsync(Encoding.UTF8.GetBytes(content), stopping.Token);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        stopping.Cancel();
        listener.Stop();
        await worker;
        stopping.Dispose();
    }
}

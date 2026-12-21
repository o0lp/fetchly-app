using System.Diagnostics;
using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class BootstrapTests
{
    [TestMethod]
    public async Task MatchingCachedPackageCanReplaceTheFeed()
    {
        using var scope = TestLogs.BeginScope();
        using var fixture = new BootstrapFixture();
        var prepared = fixture.CreatePackage("prepared.nupkg", "matching content");
        fixture.Cache(prepared);
        fixture.SeedFeed("previous feed");
        var result = await fixture.PrepareAsync(prepared);
        result.ExitCode.IsEqualTo(0);
        result.Output.ContainsText("is ready");
        File.ReadAllBytes(fixture.FeedPackage).SequenceEqual(File.ReadAllBytes(prepared)).IsTrue("Prepared package copied to feed");
        File.ReadAllBytes(fixture.CachedPackage).SequenceEqual(File.ReadAllBytes(prepared)).IsTrue("Matching cache retained");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task MismatchedCacheRejectsPreparationWithoutChangingFeedOrCache()
    {
        using var scope = TestLogs.BeginScope();
        using var fixture = new BootstrapFixture();
        var cached = fixture.CreatePackage("cached.nupkg", "installed build");
        var prepared = fixture.CreatePackage("prepared.nupkg", "different build with the same version");
        fixture.Cache(cached);
        fixture.SeedFeed("original feed bytes");
        var originalFeed = File.ReadAllBytes(fixture.FeedPackage);
        var originalCache = File.ReadAllBytes(fixture.CachedPackage);
        var result = await fixture.PrepareAsync(prepared);
        result.ExitCode.IsEqualTo(1);
        result.Output.ContainsText("differs from");
        result.Output.ContainsText("NUGET_PACKAGES");
        result.Output.ContainsText("dotnet restore --force");
        result.Output.Contains("is ready", StringComparison.Ordinal).IsEqualTo(false);
        File.ReadAllBytes(fixture.FeedPackage).SequenceEqual(originalFeed).IsTrue("Feed preserved after mismatch");
        File.ReadAllBytes(fixture.CachedPackage).SequenceEqual(originalCache).IsTrue("Cache preserved after mismatch");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task FreshIsolatedCacheOverrideMakesRecoveryActionable()
    {
        using var scope = TestLogs.BeginScope();
        using var fixture = new BootstrapFixture();
        var cached = fixture.CreatePackage("cached.nupkg", "old repo-local build");
        var prepared = fixture.CreatePackage("prepared.nupkg", "new selected build");
        fixture.Cache(cached);
        fixture.SeedFeed("old feed");
        var result = await fixture.PrepareAsync(prepared, Path.Combine(fixture.Root, "fresh-cache"));
        result.ExitCode.IsEqualTo(0);
        File.ReadAllBytes(fixture.FeedPackage).SequenceEqual(File.ReadAllBytes(prepared)).IsTrue("Selected build prepared");
        File.ReadAllBytes(fixture.CachedPackage).SequenceEqual(File.ReadAllBytes(cached)).IsTrue("Inactive cache not evicted");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task IncompleteCacheFailsWithoutUpdatingTheFeed()
    {
        using var scope = TestLogs.BeginScope();
        using var fixture = new BootstrapFixture();
        var prepared = fixture.CreatePackage("prepared.nupkg", "selected build");
        Directory.CreateDirectory(Path.GetDirectoryName(fixture.CachedPackage)!);
        fixture.SeedFeed("original feed");
        var original = File.ReadAllBytes(fixture.FeedPackage);
        var result = await fixture.PrepareAsync(prepared);
        result.ExitCode.IsEqualTo(1);
        result.Output.ContainsText("incomplete");
        result.Output.Contains("is ready", StringComparison.Ordinal).IsEqualTo(false);
        File.ReadAllBytes(fixture.FeedPackage).SequenceEqual(original).IsTrue("Feed preserved for incomplete cache");
        File.Exists(fixture.CachedPackage).IsEqualTo(false, "Missing cache file was not manufactured");
        scope.Log.ThrowIfFailed();
    }
}

internal sealed class BootstrapFixture : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"fetchly-bootstrap-{Guid.NewGuid():N}");
    public string FeedPackage => Path.Combine(Root, ".dependencies", "packages", "Fetchly.0.1.0.nupkg");
    public string CachedPackage => Path.Combine(Root, ".dependencies", "nuget", "fetchly", "0.1.0", "fetchly.0.1.0.nupkg");
    private string Script => Path.Combine(Root, "scripts", "Prepare-Fetchly.ps1");

    public BootstrapFixture()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Script)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Bootstrap", "Prepare-Fetchly.ps1"), Script);
    }

    public string CreatePackage(string name, string content)
    {
        var path = Path.Combine(Root, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var manifest = new StreamWriter(zip.CreateEntry("Fetchly.nuspec").Open()))
            manifest.Write("""<package><metadata><id>Fetchly</id><version>0.1.0</version></metadata></package>""");
        using (var payload = new StreamWriter(zip.CreateEntry("content/payload.txt").Open()))
            payload.Write(content);
        return path;
    }

    public void Cache(string package)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CachedPackage)!);
        File.Copy(package, CachedPackage);
    }

    public void SeedFeed(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FeedPackage)!);
        File.WriteAllText(FeedPackage, content);
    }

    public async Task<(int ExitCode, string Output)> PrepareAsync(string package, string? packageFolder = null)
    {
        var start = new ProcessStartInfo("pwsh")
        {
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-File", Script, "-PackagePath", package })
            start.ArgumentList.Add(argument);
        start.Environment.Remove("NUGET_PACKAGES");
        start.Environment["NO_COLOR"] = "1";
        if (packageFolder is not null) start.Environment["NUGET_PACKAGES"] = packageFolder;
        using var process = Process.Start(start) ?? throw new IOException("Could not start PowerShell bootstrap verification.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try { await process.WaitForExitAsync(timeout.Token); }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
        return (process.ExitCode, await output + await error);
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}

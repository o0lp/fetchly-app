using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;
using Softly;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class ProjectTests
{
    [TestMethod]
    public async Task RoundTripsPortableProjectsAndRejectsFutureFormats()
    {
        using var scope = TestLogs.BeginScope();
        var path = Path.Combine(Path.GetTempPath(), $"fetchly-{Guid.NewGuid():N}.json");
        try
        {
            var original = new ApiProject
            {
                Name = "Team API",
                Variables = new() { ["id"] = "42" },
                Tests = [new ApiTest { Name = "Get pet", Url = "{{baseUrl}}/pets/{{id}}" }]
            };
            await ProjectStore.SaveAsync(original, path);
            var restored = await ProjectStore.LoadAsync(path);
            restored.Name.IsEqualTo(original.Name);
            restored.Tests.Single().Url.IsEqualTo(original.Tests.Single().Url);
            restored.Variables["id"].IsEqualTo("42");
            await File.WriteAllTextAsync(path, """{"FormatVersion":99}""");
            await Assertions.ThrowsAsync<InvalidDataException>(() => ProjectStore.LoadAsync(path), "Reject future project format");
            await File.WriteAllTextAsync(path, """{"Tests":null}""");
            await Assertions.ThrowsAsync<InvalidDataException>(() => ProjectStore.LoadAsync(path), "Reject null test collection");
            scope.Log.ThrowIfFailed();
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void ExpandsOnlyDeclaredVariablesAndPreservesValues()
    {
        using var scope = TestLogs.BeginScope();
        var values = RequestVariables.ParseLines("id=42\ntoken=a=b=c");
        RequestVariables.Expand("/pets/{{id}}?token={{token}}", values).IsEqualTo("/pets/42?token=a=b=c");
        Assertions.Throws<InvalidDataException>(() => RequestVariables.Expand("{{missing}}", values), "Reject missing variable");
        Assertions.Throws<InvalidDataException>(() => RequestVariables.ParseLines("missing separator"), "Reject invalid variable line");
        Assertions.Throws<InvalidDataException>(() => RequestVariables.ParseLines("token=a\ntoken=b"), "Reject duplicate variable");
        scope.Log.ThrowIfFailed();
    }
}

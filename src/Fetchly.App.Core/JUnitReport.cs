using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Fetchly.App.Core;

public static class JUnitReport
{
    /// <summary>Creates a JUnit XML report. Pass results through <see cref="ResultPresentation.Prepare"/> first.</summary>
    public static XDocument Create(string name, IReadOnlyList<TestResult> results) => Create(name, results, []);

    /// <summary>Creates a JUnit XML report that also lists the tests that were switched off.</summary>
    public static XDocument Create(string name, IReadOnlyList<TestResult> results, IReadOnlyList<string> skipped)
    {
        static string Seconds(double milliseconds) => (milliseconds / 1000).ToString("F3", CultureInfo.InvariantCulture);
        static string Clean(string text) => string.Concat(text.Select(character => XmlConvert.IsXmlChar(character) ? character : '?'));
        var suite = new XElement("testsuite",
            new XAttribute("name", Clean(name)),
            new XAttribute("tests", results.Count + skipped.Count),
            new XAttribute("failures", results.Count(result => !result.Passed && result.Error is null)),
            new XAttribute("errors", results.Count(result => result.Error is not null)),
            new XAttribute("skipped", skipped.Count),
            new XAttribute("time", Seconds(results.Sum(result => result.DurationMs))));
        foreach (var result in results)
        {
            var test = new XElement("testcase", new XAttribute("classname", Clean(name)),
                new XAttribute("name", Clean(result.Name)), new XAttribute("time", Seconds(result.DurationMs)));
            var failed = result.Checks.Where(check => !check.Passed).ToArray();
            if (result.Error is not null)
                test.Add(new XElement("error", new XAttribute("message", Clean(result.Error))));
            else if (failed.Length > 0)
                test.Add(new XElement("failure", new XAttribute("message", Clean(string.Join(", ", failed.Select(check => check.Name)))),
                    Clean(string.Join('\n', failed.Select(check => $"{check.Name}: {check.Detail}")))));
            if (result.Attempts > 1) test.Add(new XElement("system-out", $"Sent {result.Attempts} times. The earlier attempts failed."));
            suite.Add(test);
        }
        foreach (var item in skipped)
            suite.Add(new XElement("testcase", new XAttribute("classname", Clean(name)), new XAttribute("name", Clean(item)), new XElement("skipped")));
        return new XDocument(new XElement("testsuites", suite));
    }
}

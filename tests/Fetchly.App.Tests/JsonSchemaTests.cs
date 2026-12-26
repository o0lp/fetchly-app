using System.Text.Json;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Automation.MSTest;
using Softly.Extensions;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class JsonSchemaTests : SoftlyTest
{
    [TestMethod]
    [DataRow("""{"type":"integer"}""", "1.0", "1.5")]
    [DataRow("""{"type":["string","null"]}""", "null", "1")]
    [DataRow("""{"type":"string","nullable":true}""", "null", "false")]
    [DataRow("""{"enum":["a",1]}""", "1.0", "\"b\"")]
    [DataRow("""{"const":null}""", "null", "0")]
    [DataRow("""{"minimum":0.1,"maximum":0.3}""", "0.3", "0.30000000000000001")]
    [DataRow("""{"minimum":1,"exclusiveMinimum":true}""", "2", "1")]
    [DataRow("""{"exclusiveMaximum":5}""", "4.9", "5")]
    [DataRow("""{"multipleOf":0.01}""", "19.99", "19.999")]
    [DataRow("""{"minLength":2,"maxLength":2}""", "\"\\ud83d\\ude00a\"", "\"abc\"")]
    [DataRow("""{"pattern":"^a+$"}""", "\"aa\"", "\"ab\"")]
    [DataRow("""{"format":"date-time"}""", "\"2026-01-31T09:30:00.123456789Z\"", "\"2026-02-31T09:30:00Z\"")]
    [DataRow("""{"format":"date"}""", "\"2026-01-31\"", "\"31-01-2026\"")]
    [DataRow("""{"format":"uuid"}""", "\"3fa85f64-5717-4562-b3fc-2c963f66afa6\"", "\"3fa85f64\"")]
    [DataRow("""{"format":"uri"}""", "\"https://example.com\"", "\"/relative\"")]
    [DataRow("""{"format":"ipv4"}""", "\"10.0.0.1\"", "\"10.0.0\"")]
    [DataRow("""{"items":{"type":"number"},"minItems":1,"uniqueItems":true}""", "[1,2]", "[1,1.0]")]
    [DataRow("""{"prefixItems":[{"type":"string"}],"items":false}""", "[\"a\"]", "[\"a\",1]")]
    [DataRow("""{"contains":{"const":1},"maxContains":1}""", "[1,2]", "[1,1]")]
    [DataRow("""{"required":["a"],"properties":{"a":{}}}""", """{"a":null}""", "{}")]
    [DataRow("""{"properties":{"a":{}},"additionalProperties":false}""", """{"a":1}""", """{"b":1}""")]
    [DataRow("""{"patternProperties":{"^x-":{"type":"string"}},"additionalProperties":{"type":"number"}}""", """{"x-a":"s","b":1}""", """{"x-a":1}""")]
    [DataRow("""{"dependentRequired":{"a":["b"]}}""", """{"b":1}""", """{"a":1}""")]
    [DataRow("""{"propertyNames":{"maxLength":1},"maxProperties":1}""", """{"a":1}""", """{"ab":1}""")]
    [DataRow("""{"allOf":[{"required":["a"]},{"required":["b"]}]}""", """{"a":1,"b":1}""", """{"a":1}""")]
    [DataRow("""{"anyOf":[{"type":"string"},{"type":"null"}]}""", "null", "1")]
    [DataRow("""{"oneOf":[{"minimum":1},{"minimum":5}]}""", "2", "6")]
    [DataRow("""{"not":{"type":"string"}}""", "1", "\"a\"")]
    [DataRow("""{"if":{"required":["a"]},"then":{"required":["b"]},"else":{"required":["c"]}}""", """{"c":1}""", """{"a":1}""")]
    [DataRow("""{"$ref":"#/$defs/node","$defs":{"node":{"required":["id"],"properties":{"next":{"$ref":"#/$defs/node"}}}}}""",
        """{"id":1,"next":{"id":2}}""", """{"id":1,"next":{}}""")]
    public void AcceptsMatchingAndRejectsOtherValues(string schema, string valid, string invalid)
    {
        var parsed = JsonSchema.Parse(schema);
        string.Join("; ", parsed.Validate(JsonDocument.Parse(valid).RootElement)).IsEqualTo("");
        (parsed.Validate(JsonDocument.Parse(invalid).RootElement).Count > 0).IsEqualTo(true);
    }

    [TestMethod]
    [DataRow("not json")]
    [DataRow("[]")]
    [DataRow("""{"requierd":["id"]}""")]
    [DataRow("""{"unevaluatedProperties":false}""")]
    [DataRow("""{"type":"int"}""")]
    [DataRow("""{"minLength":-1}""")]
    [DataRow("""{"minimum":"1"}""")]
    [DataRow("""{"pattern":"("}""")]
    [DataRow("""{"$ref":"other.json"}""")]
    [DataRow("""{"properties":{"a":{"$ref":"#/$defs/missing"}}}""")]
    public void RejectsASchemaThatCannotBeCheckedCompletely(string schema)
    {
        var rejected = false;
        try { JsonSchema.Parse(schema); }
        catch (InvalidDataException) { rejected = true; }
        rejected.IsEqualTo(true);
    }

    [TestMethod]
    public void ReportsPathsAndStopsEndlessSchemas()
    {
        var schema = JsonSchema.Parse("""{"properties":{"items":{"items":{"properties":{"odd name":{"type":"string"}}}}}}""");
        schema.Validate(JsonDocument.Parse("""{"items":[{},{"odd name":1}]}""").RootElement).Single()
            .IsEqualTo("$.items[1]['odd name']: expected string, received number.");

        (JsonSchema.Parse("""{"$ref":"#"}""").Validate(JsonDocument.Parse("1").RootElement).Count > 0).IsEqualTo(true);
        var stopped = false;
        try { JsonSchema.Parse("""{"allOf":[{"$ref":"#"},{"$ref":"#"}]}""").Validate(JsonDocument.Parse("1").RootElement); }
        catch (InvalidDataException) { stopped = true; }
        stopped.IsEqualTo(true);
    }

    [TestMethod]
    public void ResponsesMayLeaveOutWriteOnlyProperties()
    {
        var schema = JsonSchema.Parse("""{"required":["id","password"],"properties":{"password":{"type":"string","writeOnly":true}}}""");
        schema.Validate(JsonDocument.Parse("""{"id":1}""").RootElement).Count.IsEqualTo(0);
        schema.Validate(JsonDocument.Parse("{}").RootElement).Count.IsEqualTo(1);
    }
}

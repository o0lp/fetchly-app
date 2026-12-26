using System.Text.Json;
using Fetchly.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Automation.MSTest;
using Softly.Extensions;

namespace Fetchly.App.Tests;

[TestClass]
public sealed class CollectionImportTests : SoftlyTest
{
    private const string Collection = """
        {"info":{"name":"Shop","schema":"https://schema.getpostman.com/json/collection/v2.1.0/collection.json"},
         "auth":{"type":"bearer","bearer":[{"key":"token","value":"literal-secret"}]},
         "variable":[{"key":"baseUrl","value":"https://shop.example.com/"},{"key":"user-id","value":"7"}],
         "item":[
          {"name":"Orders","auth":{"type":"basic","basic":[{"key":"username","value":"u"},{"key":"password","value":"{{pass-word}}"}]},"item":[
            {"name":"Create","event":[{"listen":"test","script":{"exec":["pm.test('ok', () => {","  pm.response.to.have.status(201);","});"]}}],
             "request":{"method":"POST","header":[{"key":"X-A","value":"1"},{"key":"X-Off","value":"1","disabled":true}],
              "body":{"mode":"raw","raw":"{\"id\":\"{{$guid}}\"}"},
              "url":{"raw":"{{baseUrl}}/users/:user/orders?a=1&b=2","query":[{"key":"a","value":"1"},{"key":"b","value":"2","disabled":true}],
                     "variable":[{"key":"user","value":"{{user-id}}"}]}}}]},
          {"name":"Upload","request":{"method":"POST","url":"{{baseUrl}}/files","auth":{"type":"noauth"},
             "body":{"mode":"formdata","formdata":[{"key":"note","value":"x","type":"text"},{"key":"file","type":"file","src":"/home/me/pets.csv"}]}}},
          {"name":"Simple","request":"https://other.example.com/health"}]}
        """;

    [TestMethod]
    public void ImportsAPostmanCollectionWithoutItsSecretsOrScripts()
    {
        var project = OpenApiImporter.Parse(Collection);
        $"{project.Name} {project.BaseUrl} {project.Variables["user_id"]}".IsEqualTo("Shop https://shop.example.com 7");
        $"{project.Auth.Kind} {project.Auth.Token}".IsEqualTo("Bearer token {{token}}");
        JsonSerializer.Serialize(project).Contains("literal-secret").IsEqualTo(false);

        string.Join('|', project.Tests.Select(test => test.Name)).IsEqualTo("Orders / Create|Upload|Simple");
        var create = project.Tests[0];
        $"{create.Method} {create.Url} {create.ExpectedStatus} {create.Tags} {create.Headers}"
            .IsEqualTo("POST {{baseUrl}}/users/{{user_id}}/orders?a=1 201 Orders X-A: 1");
        $"{create.Auth.Kind} {create.Auth.Username} {create.Auth.Password}".IsEqualTo("Basic u {{pass_word}}");
        create.Body.ContainsText("{{$guid}}");
        $"{project.Tests[1].BodyKind} {project.Tests[1].Body} {project.Tests[1].Auth.Kind}".IsEqualTo("Multipart form note=x\nfile=@pets.csv No auth");
        $"{project.Tests[2].Url} {project.Tests[2].Auth.Kind}".IsEqualTo($"https://other.example.com/health {ApiAuth.Inherit}");
        string.Join(' ', project.ImportNotes).ContainsText("Scripts were not imported.");
        string.Join(' ', project.ImportNotes).ContainsText("Set token as a private override.");
    }

    [TestMethod]
    public void ImportsSwagger2BodiesFormsAndSchemas()
    {
        var project = OpenApiImporter.Parse("""
            swagger: "2.0"
            info: { title: Old, version: "1" }
            host: old.example.com
            basePath: /v1
            schemes: [http, https]
            definitions:
              Pet: { type: object, required: [id], properties: { id: { type: integer }, name: { type: string, example: Milo } } }
            paths:
              /pets:
                post:
                  parameters: [{ in: body, name: body, schema: { $ref: "#/definitions/Pet" } }]
                  responses: { "201": { description: ok, schema: { $ref: "#/definitions/Pet" } } }
              /photo:
                post:
                  parameters: [{ in: formData, name: title, type: string }, { in: formData, name: image, type: file }]
                  responses: { default: { description: ok } }
            """);
        project.BaseUrl.IsEqualTo("https://old.example.com/v1");
        var pets = project.Operations[0];
        $"{pets.Body} {pets.ExpectedStatus}".IsEqualTo("""{"id":1,"name":"Milo"} 201""");
        var schema = JsonSchema.Parse(pets.ResponseSchema);
        schema.Validate(JsonDocument.Parse("""{"id":1}""").RootElement).Count.IsEqualTo(0);
        schema.Validate(JsonDocument.Parse("""{"name":"x"}""").RootElement).Count.IsEqualTo(1);
        $"{project.Operations[1].BodyKind} {project.Operations[1].Body}".IsEqualTo("Multipart form title=string\nimage=@file");
        project.Operations[1].ResponseSchema.IsEqualTo("");
    }

    [TestMethod]
    public void KeepsOnlyCompleteResponseSchemasAndUsesServerDefaults()
    {
        var project = OpenApiImporter.Parse("""
            {"openapi":"3.1.0","servers":[{"url":"https://{region}.example.com","variables":{"region":{"default":"eu"}}}],
             "paths":{
              "/tree":{"get":{"responses":{"200":{"content":{"application/problem+json":{"schema":{"$ref":"#/components/schemas/Node"}}}}}}},
              "/odd":{"get":{"responses":{"200":{"content":{"application/json":{"schema":{"unevaluatedProperties":false}}}}}}},
              "/form":{"post":{"requestBody":{"content":{"multipart/form-data":{"schema":{"properties":{"note":{"type":"string"},"file":{"type":"string","format":"binary"}}}}}}}}},
             "components":{"schemas":{"Unused":{},"Leaf":{"type":"string"},
              "Node":{"properties":{"leaf":{"$ref":"#/components/schemas/Leaf"},"next":{"$ref":"#/components/schemas/Node"}}}}}}
            """);
        project.BaseUrl.IsEqualTo("https://eu.example.com");
        var schema = project.Operations[0].ResponseSchema;
        schema.Contains("Unused").IsEqualTo(false);
        JsonSchema.Parse(schema).Validate(JsonDocument.Parse("""{"next":{"leaf":1}}""").RootElement).Single()
            .IsEqualTo("$.next.leaf: expected string, received number.");
        project.Operations[1].ResponseSchema.IsEqualTo("");
        $"{project.Operations[2].BodyKind} {project.Operations[2].Body}".IsEqualTo("Multipart form note=string\nfile=@file");
    }

    [TestMethod]
    public void CurlCommandsKeepFormsAndSignIn()
    {
        var form = CurlCommand.Parse("curl https://example.com -F 'a=1' -F 'file=@pets.csv;type=text/csv'", out _);
        $"{form.Method} {form.BodyKind} {form.Body}".IsEqualTo("POST Multipart form a=1\nfile=@pets.csv;type=text/csv");
        form.Auth = new() { Kind = ApiAuth.Basic, Username = "u", Password = "{{password}}" };
        var command = CurlCommand.Format(form, new Dictionary<string, string>());
        command.ContainsText("--user 'u:{{password}}'");
        command.ContainsText("--form 'file=@pets.csv;type=text/csv'");
        CurlCommand.Format(new ApiTest { Url = "https://example.com", Auth = new() { Kind = ApiAuth.ApiKey, KeyName = "k", KeyValue = "{{v}}", KeyInQuery = true } },
            new Dictionary<string, string>()).ContainsText("https://example.com?k={{v}}");
        var encoded = CurlCommand.Format(new ApiTest { Method = "POST", Url = "https://example.com", BodyKind = RequestBody.Form, Body = "q=a b" }, new Dictionary<string, string>());
        CurlCommand.Parse(encoded, out _).Body.IsEqualTo("q=a%20b");
    }
}

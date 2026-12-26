using System.Net.Http.Headers;
using System.Text;

namespace Fetchly.App.Core;

/// <summary>How a request signs in. Every value can use {{variables}}; keep real secrets in private overrides.</summary>
public sealed class ApiAuth
{
    public const string Inherit = "Inherit from workspace";
    public const string None = "No auth";
    public const string Bearer = "Bearer token";
    public const string Basic = "Basic";
    public const string ApiKey = "API key";
    public const string ClientCredentials = "OAuth 2.0 client credentials";

    /// <summary>The types a workspace can use. A test can also use <see cref="Inherit"/>.</summary>
    public static readonly string[] Kinds = [None, Bearer, Basic, ApiKey, ClientCredentials];

    public string Kind { get; set; } = None;

    /// <summary>The token of a bearer sign-in.</summary>
    public string Token { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";

    /// <summary>The header or query parameter that carries an API key.</summary>
    public string KeyName { get; set; } = "";
    public string KeyValue { get; set; } = "";
    public bool KeyInQuery { get; set; }
    public string TokenUrl { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string Scope { get; set; } = "";

    /// <summary>Sends the client ID and secret as form fields instead of a Basic header, which some servers need.</summary>
    public bool CredentialsInBody { get; set; }

    /// <summary>The texts that the selected type uses, for finding variables.</summary>
    internal IEnumerable<string> Texts() => Kind switch
    {
        Bearer => [Token],
        Basic => [Username, Password],
        ApiKey => [KeyName, KeyValue],
        ClientCredentials => [TokenUrl, ClientId, ClientSecret, Scope],
        _ => []
    };

    internal ApiAuth Expand(IReadOnlyDictionary<string, string> variables)
    {
        // Only the values in use are expanded, so a leftover value of another type cannot stop a run.
        var used = Texts().ToHashSet(StringComparer.Ordinal);
        string Text(string value) => used.Contains(value) ? RequestVariables.Expand(value, variables) : "";
        return new ApiAuth
        {
            Kind = Kind, Token = Text(Token), Username = Text(Username), Password = Text(Password),
            KeyName = Text(KeyName), KeyValue = Text(KeyValue), KeyInQuery = KeyInQuery, TokenUrl = Text(TokenUrl),
            ClientId = Text(ClientId), ClientSecret = Text(ClientSecret), Scope = Text(Scope), CredentialsInBody = CredentialsInBody
        };
    }

    /// <summary>Rejects an incomplete sign-in, which would otherwise be sent as an anonymous request.</summary>
    internal void Validate()
    {
        void Require(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException($"{Kind} auth needs a {name}.");
        }
        switch (Kind)
        {
            case None or Inherit: break;
            case Bearer: Require(Token, "token"); break;
            case Basic:
                Require(Username, "username");
                if (Username.Contains(':')) throw new InvalidDataException("A Basic auth username cannot contain a colon.");
                break;
            case ApiKey: Require(KeyName, "name"); Require(KeyValue, "value"); break;
            case ClientCredentials:
                Require(TokenUrl, "token URL");
                Require(ClientId, "client ID");
                Require(ClientSecret, "client secret");
                OpenApiImporter.RequireHttpUrl(TokenUrl);
                break;
            default: throw new InvalidDataException($"Unknown auth type: {Kind}.");
        }
    }

    /// <summary>The header to send, or null when the type does not use a fixed header.</summary>
    internal KeyValuePair<string, string>? Header() => Kind switch
    {
        Bearer => new("Authorization", $"Bearer {Token}"),
        Basic => new("Authorization", $"Basic {EncodedCredentials()}"),
        ApiKey when !KeyInQuery => new(KeyName, KeyValue),
        _ => null
    };

    internal Uri AddQuery(Uri uri)
    {
        if (Kind != ApiKey || !KeyInQuery) return uri;
        var query = uri.Query.TrimStart('?');
        return new UriBuilder(uri)
        {
            Query = $"{query}{(query.Length > 0 ? "&" : "")}{Uri.EscapeDataString(KeyName)}={Uri.EscapeDataString(KeyValue)}"
        }.Uri;
    }

    /// <summary>Values to mask in results, including the encoded forms that are sent.</summary>
    internal IEnumerable<string> Secrets() => Kind switch
    {
        Bearer => [Token],
        Basic => [Password, EncodedCredentials()],
        ApiKey => [KeyValue, Uri.EscapeDataString(KeyValue)],
        ClientCredentials => [ClientSecret],
        _ => []
    };

    internal static AuthenticationHeaderValue BearerHeader(string token) => new("Bearer", token);

    private string EncodedCredentials() => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:{Password}"));
}

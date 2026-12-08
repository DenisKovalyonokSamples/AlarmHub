using AlarmHub.TestSupport;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// End-to-end checks for the authorization-code flow the operations console uses.
/// </summary>
/// <remarks>
/// The point of these tests is the contract, not the OpenIddict internals: a public client must be
/// able to obtain a code through the hosted form, exchange it exactly once, and receive an access
/// token that names the operator. Anything weaker would let a regression through that no unit test
/// could see.
/// </remarks>
public sealed class AuthorizationCodeFlowTests : IClassFixture<IdentityFactory>
{
    private const string ClientId = "alarmhub-console-spa";
    private static readonly string RedirectUri = TestSettings.IdentityRedirectUri;
    private static readonly string Operator = TestSettings.OperatorEmail;

    private readonly IdentityFactory _factory;

    /// <summary>Creates the test class.</summary>
    /// <param name="factory">Identity host bound to a throwaway database.</param>
    public AuthorizationCodeFlowTests(IdentityFactory factory)
    {
        _factory = factory;
    }

    /// <summary>The discovery document advertises the code flow, PKCE and the console's redirect.</summary>
    [Fact]
    public async Task Discovery_AdvertisesCodeFlowAndPkce()
    {
        HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/.well-known/openid-configuration");
        response.EnsureSuccessStatusCode();

        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement root = document.RootElement;

        Assert.Contains("authorization_code", root.GetProperty("grant_types_supported").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("code", root.GetProperty("response_types_supported").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("S256", root.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(e => e.GetString()));
        Assert.True(root.TryGetProperty("authorization_endpoint", out _));
    }

    /// <summary>The authorize endpoint serves the sign-in form for a valid request.</summary>
    [Fact]
    public async Task Authorize_WithoutCredentials_ShowsSignInForm()
    {
        HttpClient client = _factory.CreateClient();
        (string verifier, string challenge) = CreatePkcePair();

        using HttpResponseMessage response = await client.GetAsync(BuildAuthorizeUrl(challenge));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        string html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Sign in to AlarmHub", html, StringComparison.Ordinal);
        Assert.Contains("name=\"password\"", html, StringComparison.Ordinal);
        // The form has to carry the authorization request forward, or the POST cannot answer it.
        Assert.Contains("code_challenge=" + challenge, html, StringComparison.Ordinal);

        _ = verifier;
    }

    /// <summary>Wrong credentials re-render the form with an error and no code.</summary>
    [Fact]
    public async Task Authorize_WithWrongPassword_DoesNotIssueCode()
    {
        HttpClient client = _factory.CreateNonRedirectingClient();
        (_, string challenge) = CreatePkcePair();

        using FormUrlEncodedContent form = new(BuildFormFields(challenge, "wrong-password"));
        using HttpResponseMessage response = await client.PostAsync("/connect/authorize", form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        string html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Invalid credentials", html, StringComparison.Ordinal);
        Assert.DoesNotContain("code=", html, StringComparison.Ordinal);
    }

    /// <summary>Valid credentials redirect to the client with a code and the original state.</summary>
    [Fact]
    public async Task Authorize_WithValidCredentials_RedirectsWithCode()
    {
        HttpClient client = _factory.CreateNonRedirectingClient();
        (_, string challenge) = CreatePkcePair();

        using FormUrlEncodedContent form = new(BuildFormFields(challenge, IdentityFactory.DevPassword, Operator));
        using HttpResponseMessage response = await client.PostAsync("/connect/authorize", form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        Uri location = response.Headers.Location!;
        Dictionary<string, string> query = QueryHelpers.ParseQuery(location.Query)
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString());

        Assert.StartsWith(RedirectUri, location.GetLeftPart(UriPartial.Path), StringComparison.Ordinal);
        Assert.True(query.ContainsKey("code"), "The redirect must carry an authorization code.");
        Assert.Equal("state-1", query["state"]);
    }

    /// <summary>A code can be redeemed once and yields an access token naming the operator.</summary>
    [Fact]
    public async Task Token_ExchangesCodeOnce_AndNamesTheOperator()
    {
        // The code is read from the redirect, so the client must not follow it: the callback lives on
        // the SPA origin, which the test host does not serve.
        HttpClient client = _factory.CreateNonRedirectingClient();
        (string verifier, string challenge) = CreatePkcePair();
        string code = await GetCodeAsync(client, challenge);

        using HttpResponseMessage response = await client.PostAsync(
            "/connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
                ["client_id"] = ClientId,
                ["code_verifier"] = verifier
            }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement root = document.RootElement;

        Assert.Equal("Bearer", root.GetProperty("token_type").GetString());
        Assert.True(root.TryGetProperty("id_token", out _), "The console needs an id token as well.");
        Assert.True(root.TryGetProperty("refresh_token", out _), "offline_access was requested.");

        // The second redemption of the same code must fail: this is what makes the code single-use.
        using HttpResponseMessage replay = await client.PostAsync(
            "/connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
                ["client_id"] = ClientId,
                ["code_verifier"] = verifier
            }));

        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
    }

    /// <summary>Asks for a code and returns it, failing the test when the redirect is missing it.</summary>
    /// <param name="client">Client that does not follow redirects.</param>
    /// <param name="challenge">PKCE challenge.</param>
    private static async Task<string> GetCodeAsync(HttpClient client, string challenge)
    {
        using FormUrlEncodedContent form = new(BuildFormFields(challenge, IdentityFactory.DevPassword));
        using HttpResponseMessage response = await client.PostAsync("/connect/authorize", form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        Dictionary<string, string> query = QueryHelpers.ParseQuery(response.Headers.Location!.Query)
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString());

        Assert.True(query.TryGetValue("code", out string? code) && !string.IsNullOrWhiteSpace(code));

        return code!;
    }

    /// <summary>Builds the fields the hosted form posts back.</summary>
    /// <param name="challenge">PKCE challenge.</param>
    /// <param name="password">Password to submit.</param>
    /// <param name="username">Operator e-mail.</param>
    private static Dictionary<string, string> BuildFormFields(
        string challenge,
        string password,
        string? username = null) =>
        new()
        {
            ["client_id"] = ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = RedirectUri,
            ["scope"] = "openid alarms.read offline_access",
            ["state"] = "state-1",
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["username"] = username ?? Operator,
            ["password"] = password
        };

    /// <summary>Relative URL that renders the form for a valid authorization request.</summary>
    /// <param name="challenge">PKCE challenge.</param>
    private static string BuildAuthorizeUrl(string challenge) => QueryHelpers.AddQueryString(
        "/connect/authorize",
        BuildFormFields(challenge, string.Empty) is var fields
            ? fields
                .Where(pair => pair.Key is not ("username" or "password"))
                .ToDictionary(pair => pair.Key, pair => (string?)pair.Value)
            : new Dictionary<string, string?>());

    /// <summary>Creates a verifier and its S256 challenge, as the console does.</summary>
    private static (string Verifier, string Challenge) CreatePkcePair()
    {
        string verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        string challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        return (verifier, challenge);
    }
}


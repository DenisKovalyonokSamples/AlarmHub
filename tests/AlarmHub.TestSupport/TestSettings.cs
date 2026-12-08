using System.Reflection;
using Microsoft.Extensions.Configuration;

namespace AlarmHub.TestSupport;

/// <summary>
/// Test configuration read from the embedded <c>appsettings.test.json</c>.
/// </summary>
/// <remarks>
/// Tests need host names, origins and addresses just like the services do, and they belong in a
/// configuration file for the same reason: changing one must not require touching test code. The file
/// is embedded in this assembly so no test project can forget to copy it.
/// </remarks>
public static class TestSettings
{
    private const string ResourceName = "AlarmHub.TestSupport.appsettings.test.json";

    private static readonly Lazy<IConfiguration> Configuration = new(Load);

    /// <summary>Configuration built from the embedded file.</summary>
    public static IConfiguration Root => Configuration.Value;

    /// <summary>Address the API is published on inside the test host.</summary>
    public static string ApiBaseAddress => GetRequired("Services:ApiBaseAddress");

    /// <summary>Address used when a fake HTTP client needs a plausible base URL.</summary>
    public static string TestApiBaseAddress => GetRequired("Services:TestApiBaseAddress");

    /// <summary>Origins the CORS tests feed into the configuration.</summary>
    public static IReadOnlyList<string> CorsOrigins =>
        Root.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];

    /// <summary>Callback the authorization-code tests use; must match the registered client.</summary>
    public static string IdentityRedirectUri => GetRequired("Identity:RedirectUri");

    /// <summary>Operator account the identity tests sign in with.</summary>
    public static string OperatorEmail => GetRequired("Identity:OperatorEmail");

    /// <summary>Domain of the addresses the tests invent for panels and contacts.</summary>
    public static string EmailDomain => GetRequired("TestData:EmailDomain");

    /// <summary>Domain used for customer records created through the API.</summary>
    public static string CustomerEmailDomain => GetRequired("TestData:CustomerEmailDomain");

    /// <summary>Inbox the notification tests assert on.</summary>
    public static string DefaultRecipient => GetRequired("TestData:DefaultRecipient");

    /// <summary>Builds a unique address in the configured domain.</summary>
    /// <param name="prefix">Local part, for example <c>portal</c>.</param>
    public static string Email(string prefix) =>
        $"{prefix}+{Guid.NewGuid():N}@{EmailDomain}";

    /// <summary>Builds a unique customer address in the configured domain.</summary>
    /// <param name="prefix">Local part, for example <c>integration</c>.</param>
    public static string CustomerEmail(string prefix) =>
        $"{prefix}+{Guid.NewGuid():N}@{CustomerEmailDomain}";

    private static string GetRequired(string key) =>
        Root[key] is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Test configuration value '{key}' is missing from appsettings.test.json");

    private static IConfiguration Load()
    {
        Assembly assembly = typeof(TestSettings).Assembly;

        using Stream stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing");

        return new ConfigurationBuilder()
            .AddJsonStream(stream)
            .Build();
    }
}

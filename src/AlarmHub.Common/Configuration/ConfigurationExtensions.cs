using Microsoft.Extensions.Configuration;

namespace AlarmHub.Common.Configuration;

/// <summary>
/// Reads configuration values that must be present.
/// </summary>
/// <remarks>
/// Environment-specific values (service addresses, audiences, CORS origins) live in appsettings and
/// are overridden by environment variables in containers. A missing value is a deployment mistake, so
/// the service refuses to start with a message naming the key instead of silently falling back to a
/// developer's localhost URL.
/// </remarks>
public static class ConfigurationExtensions
{
    /// <summary>Returns the value of a key or throws when it is missing or blank.</summary>
    /// <param name="configuration">Configuration to read.</param>
    /// <param name="key">Key to look up.</param>
    public static string GetRequiredValue(this IConfiguration configuration, string key) =>
        configuration[key] is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException(
                $"Configuration value '{key}' is missing. Set it in appsettings.json or as an environment variable");

    /// <summary>Returns the string array stored under a key, or an empty array when it is missing.</summary>
    /// <param name="configuration">Configuration to read.</param>
    /// <param name="key">Key to look up.</param>
    public static string[] GetStringArray(this IConfiguration configuration, string key)
    {
        string[] values = configuration.GetSection(key).Get<string[]>() ?? [];

        return values.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
    }
}

using AlarmHub.TestSupport;
﻿using AlarmHub.Common.Configuration;
using Microsoft.Extensions.Configuration;

namespace AlarmHub.UnitTests.Common;

/// <summary>
/// Configuration that must be present fails fast, and list values come back without blanks.
/// </summary>
/// <remarks>
/// The alternative вЂ” a localhost fallback hidden in code вЂ” is exactly the bug that let the
/// notification service call itself instead of the API without anyone noticing.
/// </remarks>
public sealed class ConfigurationExtensionsTests
{
    /// <summary>A configured value is returned unchanged.</summary>
    [Fact]
    public void RequiredValue_ReturnsConfiguredValue()
    {
        IConfiguration configuration = Build(new Dictionary<string, string?>
        {
            ["Services:ApiBaseAddress"] = TestSettings.ApiBaseAddress
        });

        Assert.Equal(TestSettings.ApiBaseAddress, configuration.GetRequiredValue("Services:ApiBaseAddress"));
    }

    /// <summary>A missing value names the key, so the deployment log says what to fix.</summary>
    [Fact]
    public void RequiredValue_Throws_WhenMissing()
    {
        IConfiguration configuration = Build([]);

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => configuration.GetRequiredValue("Services:ApiBaseAddress"));

        Assert.Contains("Services:ApiBaseAddress", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Blank values are treated as missing.</summary>
    [Fact]
    public void RequiredValue_Throws_WhenBlank()
    {
        IConfiguration configuration = Build(new Dictionary<string, string?>
        {
            ["Auth:Authority"] = "   "
        });

        Assert.Throws<InvalidOperationException>(() => configuration.GetRequiredValue("Auth:Authority"));
    }

    /// <summary>Origins are read as a list, and empty entries are dropped.</summary>
    [Fact]
    public void StringArray_DropsEmptyEntries()
    {
        IConfiguration configuration = Build(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = TestSettings.CorsOrigins[0],
            ["Cors:AllowedOrigins:1"] = "",
            ["Cors:AllowedOrigins:2"] = TestSettings.CorsOrigins[1]
        });

        string[] origins = configuration.GetStringArray("Cors:AllowedOrigins");

        Assert.Equal(TestSettings.CorsOrigins, origins);
    }

    /// <summary>A missing list is an empty list, not a crash.</summary>
    [Fact]
    public void StringArray_ReturnsEmpty_WhenMissing()
    {
        IConfiguration configuration = Build([]);

        Assert.Empty(configuration.GetStringArray("Cors:AllowedOrigins"));
    }

    private static IConfiguration Build(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}


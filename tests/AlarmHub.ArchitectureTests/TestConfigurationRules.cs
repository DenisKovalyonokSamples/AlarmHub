using System.Text.RegularExpressions;

namespace AlarmHub.ArchitectureTests;

/// <summary>
/// Guards the "no hardcoded environment values" rule across the test projects.
/// </summary>
/// <remarks>
/// A URL or an e-mail buried in a test method is as hard to change as one buried in a service, and it
/// quietly makes the suite lie about where it runs. The rule is cheap to check mechanically, so it is
/// checked instead of remembered: values belong to appsettings.test.json and are read through
/// <c>TestSupport.TestSettings</c>.
/// </remarks>
public sealed class TestConfigurationRules
{
    private static readonly Regex HardcodedUrl = new("\"(https?)://[^\"]+\"", RegexOptions.Compiled);

    private static readonly Regex HardcodedAlarmHubAddress =
        new("\"[^\"]*@alarmhub\\.(local|test)\"", RegexOptions.Compiled);

    /// <summary>Test sources contain no literal URL.</summary>
    [Fact]
    public void TestSources_DoNotContainLiteralUrls()
    {
        AssertNoMatch(HardcodedUrl, "URL");
    }

    /// <summary>Test sources contain no literal alarm-hub address.</summary>
    [Fact]
    public void TestSources_DoNotContainLiteralAddresses()
    {
        AssertNoMatch(HardcodedAlarmHubAddress, "e-mail");
    }

    private static void AssertNoMatch(Regex pattern, string kind)
    {
        string testsRoot = FindTestsDirectory();
        List<string> violations = [];

        foreach (string file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            // The support project owns the one file where such values are allowed.
            if (file.Contains("TestSupport", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (file.Contains("TestConfigurationRules", StringComparison.Ordinal))
            {
                continue;
            }

            string[] lines = File.ReadAllLines(file);

            for (int index = 0; index < lines.Length; index++)
            {
                if (pattern.IsMatch(lines[index]))
                {
                    violations.Add($"{Path.GetFileName(file)}:{index + 1}: {lines[index].Trim()}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"A literal {kind} belongs in tests/AlarmHub.TestSupport/appsettings.test.json:{Environment.NewLine}"
            + string.Join(Environment.NewLine, violations));
    }

    /// <summary>Walks up from the test binaries until the tests folder is found.</summary>
    private static string FindTestsDirectory()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "tests");

            if (Directory.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "AlarmHub.slnx")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("The tests directory could not be located from the test output path");
    }
}

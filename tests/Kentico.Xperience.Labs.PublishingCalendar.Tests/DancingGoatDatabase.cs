using System.Text.Json;

namespace Kentico.Xperience.Labs.PublishingCalendar.Tests;

/// <summary>
/// Connection to the local DancingGoat database for the <c>DancingGoatDatabase</c> test category:
/// <c>PUBLISHING_CALENDAR_TEST_CONNECTION_STRING</c>, else <c>CMSConnectionString</c> in
/// <c>examples/DancingGoat/appsettings.json</c>.
/// </summary>
internal static class DancingGoatDatabase
{
    public static string GetConnectionString()
    {
        string? fromEnvironment = Environment.GetEnvironmentVariable("PUBLISHING_CALENDAR_TEST_CONNECTION_STRING");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return fromEnvironment;
        }

        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        string appSettings = Path.Combine(directory?.FullName ?? throw new InvalidOperationException("Repository root not found."),
            "examples", "DancingGoat", "appsettings.json");
        using var json = JsonDocument.Parse(File.ReadAllText(appSettings));

        return json.RootElement.GetProperty("ConnectionStrings").GetProperty("CMSConnectionString").GetString()
            ?? throw new InvalidOperationException("CMSConnectionString missing.");
    }
}

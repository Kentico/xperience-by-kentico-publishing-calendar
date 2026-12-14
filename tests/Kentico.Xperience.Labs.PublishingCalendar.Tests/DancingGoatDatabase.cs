using System.Text.Json;
using System.Xml.Linq;

namespace Kentico.Xperience.Labs.PublishingCalendar.Tests;

/// <summary>
/// Connection to the DancingGoat database for the <c>DancingGoatDatabase</c> test category, first found of:
/// <c>PUBLISHING_CALENDAR_TEST_CONNECTION_STRING</c>; <c>ConnectionStrings:CMSConnectionString</c> in DancingGoat
/// user secrets (where <c>scripts/Initialize-Database.ps1</c> saves it locally); <c>CMSConnectionString</c> in
/// <c>examples/DancingGoat/appsettings.json</c> (where it saves it in CI).
/// </summary>
internal static class DancingGoatDatabase
{
    private const string ConnectionStringKey = "ConnectionStrings:CMSConnectionString";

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

        string dancingGoat = Path.Combine(directory?.FullName ?? throw new InvalidOperationException("Repository root not found."),
            "examples", "DancingGoat");

        return GetFromUserSecrets(dancingGoat) ?? GetFromAppSettings(dancingGoat);
    }

    private static string? GetFromUserSecrets(string dancingGoat)
    {
        string? userSecretsId = XDocument.Load(Path.Combine(dancingGoat, "DancingGoat.csproj"))
            .Descendants("UserSecretsId")
            .Select(element => element.Value.Trim())
            .FirstOrDefault();
        if (string.IsNullOrEmpty(userSecretsId))
        {
            return null;
        }

        // Same locations as Microsoft.Extensions.Configuration.UserSecrets
        string? appData = Environment.GetEnvironmentVariable("APPDATA");
        string root = !string.IsNullOrEmpty(appData)
            ? Path.Combine(appData, "Microsoft", "UserSecrets")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".microsoft", "usersecrets");
        string secretsPath = Path.Combine(root, userSecretsId, "secrets.json");
        if (!File.Exists(secretsPath))
        {
            return null;
        }

        using var json = JsonDocument.Parse(File.ReadAllText(secretsPath));
        var secrets = json.RootElement;

        // `dotnet user-secrets set` writes flat keys; a hand-edited file can nest them
        if (secrets.TryGetProperty(ConnectionStringKey, out var flat) && flat.ValueKind == JsonValueKind.String)
        {
            return flat.GetString();
        }

        return secrets.TryGetProperty("ConnectionStrings", out var section)
            && section.ValueKind == JsonValueKind.Object
            && section.TryGetProperty("CMSConnectionString", out var nested)
            && nested.ValueKind == JsonValueKind.String
            ? nested.GetString()
            : null;
    }

    private static string GetFromAppSettings(string dancingGoat)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dancingGoat, "appsettings.json")));

        return json.RootElement.GetProperty("ConnectionStrings").GetProperty("CMSConnectionString").GetString()
            ?? throw new InvalidOperationException("CMSConnectionString missing.");
    }
}

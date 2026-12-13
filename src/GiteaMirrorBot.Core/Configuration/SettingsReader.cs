using Microsoft.Extensions.Configuration;

namespace GiteaMirrorBot.Core.Configuration;

/// <summary>
/// Reads <see cref="AppSettings"/> out of the configuration – extracted so it can be
/// validated by automated tests (see GiteaMirrorBot.Tests).
/// </summary>
public static class SettingsReader
{
    /// <summary>Environment variables override secrets from the file.</summary>
    public static AppSettings Read(IConfiguration configuration)
    {
        return new AppSettings
        {
            Instance = new InstanceSettings
            {
                Name = ReadEnv("INSTANCE_NAME")
                       ?? configuration[$"{nameof(AppSettings.Instance)}:{nameof(InstanceSettings.Name)}"]
                       ?? InstanceSettings.DefaultName
            },
            Telegram = new TelegramSettings
            {
                ApiKey = ReadEnv("API_KEY")
                         ?? configuration[$"{nameof(AppSettings.Telegram)}:{nameof(TelegramSettings.ApiKey)}"]
                         ?? string.Empty,
                GroupId = ReadLong(configuration, $"{nameof(AppSettings.Telegram)}:{nameof(TelegramSettings.GroupId)}"),
                TopicId = (int)ReadLong(configuration, $"{nameof(AppSettings.Telegram)}:{nameof(TelegramSettings.TopicId)}"),
                AdminChatIds = ReadLongList(configuration, $"{nameof(AppSettings.Telegram)}:{nameof(TelegramSettings.AdminChatIds)}"),
                ApprovalEnabled = ReadBool(configuration, $"{nameof(AppSettings.Telegram)}:{nameof(TelegramSettings.ApprovalEnabled)}"),
                AllowedChatIds = ReadLongList(configuration, $"{nameof(AppSettings.Telegram)}:{nameof(TelegramSettings.AllowedChatIds)}"),
                DeniedChatIds = ReadLongList(configuration, $"{nameof(AppSettings.Telegram)}:{nameof(TelegramSettings.DeniedChatIds)}")
            },
            Gitea = new GiteaSettings
            {
                BaseUrl = ReadEnv("GITEA_BASE_URL")
                          ?? configuration[$"{nameof(AppSettings.Gitea)}:{nameof(GiteaSettings.BaseUrl)}"]
                          ?? string.Empty,
                // "ApiKey" is the recommended key name; "Token" is still accepted for backward compatibility.
                ApiKey = ReadEnv("GITEA_API_KEY")
                         ?? ReadEnv("GITEA_TOKEN")
                         ?? configuration[$"{nameof(AppSettings.Gitea)}:{nameof(GiteaSettings.ApiKey)}"]
                         ?? configuration[$"{nameof(AppSettings.Gitea)}:Token"]
                         ?? string.Empty
            },
            Http = new HttpSettings
            {
                Urls = configuration[$"{nameof(AppSettings.Http)}:{nameof(HttpSettings.Urls)}"] ?? "http://0.0.0.0:5080"
            },
            Storage = new StorageSettings
            {
                LocalConfigFile = configuration[$"{nameof(AppSettings.Storage)}:{nameof(StorageSettings.LocalConfigFile)}"]
                                  ?? StorageSettings.DefaultLocalConfigFile
            }
        };
    }

    /// <summary>
    /// Environment variables override the files, but an **empty** one counts as "not set": docker
    /// compose passes <c>${API_KEY:-}</c> as an empty string, and that must not wipe out a token that
    /// is already stored in the local settings file.
    /// </summary>
    public static string? ReadEnv(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>
    /// Reads a list of longs. Works for the array form (Telegram:AdminChatIds:0) and for a single
    /// comma separated value, which is what the Telegram__AdminChatIds environment variable yields.
    /// </summary>
    private static IReadOnlyList<long> ReadLongList(IConfiguration configuration, string key)
    {
        var raw = new List<string>();

        var inline = configuration[key];
        if (!string.IsNullOrWhiteSpace(inline))
            raw.Add(inline);

        // The array form (Telegram:AdminChatIds:0) is read by index: the order in the file is kept
        // and the enumeration order of the provider does not matter.
        for (var index = 0; ; index++)
        {
            var value = configuration[$"{key}:{index}"];
            if (string.IsNullOrWhiteSpace(value))
                break;

            raw.Add(value);
        }

        return raw
            .SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(v => long.TryParse(v, out var parsed) ? parsed : 0L)
            .Where(v => v != 0)
            .Distinct()
            .ToArray();
    }

    private static bool ReadBool(IConfiguration configuration, string key)
    {
        var raw = configuration[key];
        return bool.TryParse(raw, out var value) && value;
    }

    private static long ReadLong(IConfiguration configuration, string key)
    {
        var raw = configuration[key];
        return long.TryParse(raw, out var value) ? value : 0;
    }
}

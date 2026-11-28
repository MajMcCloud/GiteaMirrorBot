using System.Text.Json.Nodes;
using GiteaMirrorBot.Configuration;
using GiteaMirrorBot.Setup;
using Xunit;

namespace GiteaMirrorBot.Tests;

/// <summary>SA-10 – the wizard must only ever write the git-ignored local file.</summary>
public class ConfigWriterTests
{
    private static SetupConfig Config(
        string instance = "Floh's repo-archive",
        long groupId = -1001234567890,
        int topicId = 42,
        bool approval = true)
        => new()
        {
            InstanceName = instance,
            TelegramApiKey = "123456:AA-test-token",
            GroupId = groupId,
            TopicId = topicId,
            AdminChatIds = new long[] { 555000111, 555000222 },
            AllowedChatIds = new long[] { -1001234567890, 555000111, 555000222 },
            ApprovalEnabled = approval,
            GiteaBaseUrl = "https://git.example.org",
            GiteaApiKey = "gm_secret",
            HttpUrls = "http://0.0.0.0:5080"
        };

    private static JsonObject Read(string path)
        => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    [Fact]
    public void Write_StoresEveryWizardValue()
    {
        using var dir = new TempDirectory();
        var path = dir.File(ConfigWriter.LocalFileName);

        ConfigWriter.Write(path, Config());

        var root = Read(path);
        Assert.Equal("Floh's repo-archive", (string?)root["Instance"]?["Name"]);
        Assert.Equal("123456:AA-test-token", (string?)root["Telegram"]?["ApiKey"]);
        Assert.Equal(-1001234567890L, (long?)root["Telegram"]?["GroupId"]);
        Assert.Equal(42, (int?)root["Telegram"]?["TopicId"]);
        Assert.True((bool?)root["Telegram"]?["ApprovalEnabled"]);
        Assert.Equal("https://git.example.org", (string?)root["Gitea"]?["BaseUrl"]);
        Assert.Equal("gm_secret", (string?)root["Gitea"]?["ApiKey"]);
        Assert.Equal("http://0.0.0.0:5080", (string?)root["Http"]?["Urls"]);

        var admins = root["Telegram"]!["AdminChatIds"]!.AsArray();
        Assert.Equal(new long[] { 555000111, 555000222 }, admins.Select(a => (long)a!).ToArray());
    }

    [Fact]
    public void Write_ApprovalFlagIsWrittenAsChosen()
    {
        using var dir = new TempDirectory();
        var path = dir.File(ConfigWriter.LocalFileName);

        ConfigWriter.Write(path, Config(approval: true));
        Assert.True((bool?)Read(path)["Telegram"]?["ApprovalEnabled"]);

        ConfigWriter.Write(path, Config(approval: false));
        Assert.False((bool?)Read(path)["Telegram"]?["ApprovalEnabled"]);
    }

    [Fact]
    public void Write_KeepsKeysTheWizardDoesNotKnowAbout()
    {
        using var dir = new TempDirectory();
        var path = dir.File(ConfigWriter.LocalFileName);
        File.WriteAllText(path, """
            {
              "Telegram": { "GroupId": 1, "Webhook": { "Secret": "keep-me" } },
              "Gitea": { "BaseUrl": "https://old", "Token": "legacy-key", "Owner": "floh" },
              "Logging": { "Level": { "Default": "Debug" } }
            }
            """);

        ConfigWriter.Write(path, Config());

        var root = Read(path);
        Assert.Equal("keep-me", (string?)root["Telegram"]?["Webhook"]?["Secret"]);
        Assert.Equal("floh", (string?)root["Gitea"]?["Owner"]);
        Assert.Equal("Debug", (string?)root["Logging"]?["Level"]?["Default"]);
        Assert.Equal("https://git.example.org", (string?)root["Gitea"]?["BaseUrl"]);
        Assert.Null(root["Gitea"]?["Token"]);   // the legacy key would shadow ApiKey
    }

    [Fact]
    public void Write_ReplacesValuesOfAPreviousRun()
    {
        using var dir = new TempDirectory();
        var path = dir.File(ConfigWriter.LocalFileName);

        ConfigWriter.Write(path, Config(instance: "first", groupId: -1001));
        ConfigWriter.Write(path, Config(instance: "second", groupId: -1002));

        var root = Read(path);
        Assert.Equal("second", (string?)root["Instance"]?["Name"]);
        Assert.Equal(-1002L, (long?)root["Telegram"]?["GroupId"]);
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    [Fact]
    public void Write_NeverTouchesTheVersionedAppsettingsJson()
    {
        using var dir = new TempDirectory();
        var path = dir.File("appsettings.json");

        var ex = Assert.Throws<ArgumentException>(() => ConfigWriter.Write(path, Config()));
        Assert.Contains("appsettings.json", ex.Message);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Write_CreatesMissingDirectories()
    {
        using var dir = new TempDirectory();
        var path = System.IO.Path.Combine(dir.Path, "config", "nested", ConfigWriter.LocalFileName);

        ConfigWriter.Write(path, Config());

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Load_ToleratesAMissingOrBrokenFile()
    {
        using var dir = new TempDirectory();

        Assert.Empty(ConfigWriter.Load(dir.File("does-not-exist.json")));

        var broken = dir.File("broken.json");
        File.WriteAllText(broken, "{ this is not json ");
        Assert.Empty(ConfigWriter.Load(broken));
    }

    [Fact]
    public void Write_StoresTheReleasedChatIds()
    {
        using var dir = new TempDirectory();
        var path = dir.File(ConfigWriter.LocalFileName);

        ConfigWriter.Write(path, Config());

        var ids = Read(path)["Telegram"]!["AllowedChatIds"]!.AsArray();
        Assert.Equal(new long[] { -1001234567890, 555000111, 555000222 }, ids.Select(a => (long)a!).ToArray());
    }

    [Fact]
    public void Write_ReplacesTheReleasedChatIds_Of_A_PreviousRun()
    {
        using var dir = new TempDirectory();
        var path = dir.File(ConfigWriter.LocalFileName);

        ConfigWriter.Write(path, Config());
        ConfigWriter.Write(path, new SetupConfig
        {
            InstanceName = "renamed",
            TelegramApiKey = "123456:AA-test-token",
            GroupId = -1,
            TopicId = 0,
            AdminChatIds = new long[] { 555000111 },
            AllowedChatIds = new long[] { -1, 555000111 },
            ApprovalEnabled = false,
            GiteaBaseUrl = "https://git.example.org",
            GiteaApiKey = "gm_secret",
            HttpUrls = "http://0.0.0.0:5080"
        });

        var ids = Read(path)["Telegram"]!["AllowedChatIds"]!.AsArray();
        Assert.Equal(new long[] { -1, 555000111 }, ids.Select(a => (long)a!).ToArray());
    }

    /// <summary>The assistant and the configuration system have to agree on one single file.</summary>
    [Fact]
    public void The_Writer_And_The_Configuration_Use_The_Same_File_Name()
        => Assert.Equal(StorageSettings.DefaultLocalConfigFile, ConfigWriter.LocalFileName);
}

using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Setup;
using GiteaMirrorBot.Telegram;
using GiteaMirrorBot.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spectre.Console;
using ValidationResult = GiteaMirrorBot.Core.Common.ValidationResult;

namespace GiteaMirrorBot;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // Offline self-test for link detection: dotnet run -- --selftest
        if (args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
            return SelfTest.Run();

        var builder = WebApplication.CreateBuilder(args);

        ConfigureConfiguration(builder);

        var appSettings = SettingsReader.Read(builder.Configuration);

        var forcedSetup = args.Contains("--setup", StringComparer.OrdinalIgnoreCase);
        var complete = appSettings.TryValidate(out var failure);

        // The assistant checks the token itself, so a forced run skips the extra round trip.
        var tokenRejection = complete && !forcedSetup
            ? await CheckTelegramTokenAsync(appSettings.Telegram.ApiKey)
            : null;

        switch (StartupDecision.Decide(args, complete, tokenRejection is not null, !Console.IsInputRedirected))
        {
            case StartupAction.RunSetup:
                if (tokenRejection is not null)
                    AnsiConsole.MarkupLine(
                        $"[yellow]The configured bot token was rejected:[/] {Markup.Escape(tokenRejection)}");

                var configured = await RunSetupAssistantAsync(builder, appSettings);
                if (configured is null)
                    return 1;

                appSettings = configured;
                break;

            case StartupAction.Fail:
                WriteConfigurationFailure(
                    tokenRejection is null ? failure : $"Telegram:ApiKey was rejected: {tokenRejection}",
                    appSettings,
                    builder.Environment.ContentRootPath,
                    tokenRejection is null ? "Configuration incomplete" : "Bot token rejected");
                return 1;
        }

        if (!appSettings.TryValidate(out failure))
        {
            WriteConfigurationFailure(failure, appSettings, builder.Environment.ContentRootPath);
            return 1;
        }

        ConfigureWebHost(builder, appSettings);
        ConfigureServices(builder, appSettings);

        var app = builder.Build();
        ConfigureApp(app);

        WriteStartupBanner(appSettings);

        await app.RunAsync();
        return 0;
    }

    // ---------------------------------------------------------------- Configuration (TA-02)
    private static void ConfigureConfiguration(WebApplicationBuilder builder)
    {
        // Where the local file lives can only be decided by appsettings.json, the environment or the
        // command line – the file itself is what is being loaded here.
        var settings = new AppSettings
        {
            Storage = new StorageSettings
            {
                LocalConfigFile = builder.Configuration["Storage:LocalConfigFile"] ?? StorageSettings.DefaultLocalConfigFile
            }
        };

        var path = settings.ResolveLocalConfigFile(builder.Environment.ContentRootPath);
        builder.Configuration.AddJsonFile(
            new PhysicalFileProvider(System.IO.Path.GetDirectoryName(path)!),
            System.IO.Path.GetFileName(path),
            optional: true,
            reloadOnChange: false);

        builder.Services.Configure<AppSettings>(builder.Configuration);
    }

    // ---------------------------------------------------------------- First start (SA-09)
    /// <summary>
    /// Asks Telegram (<c>getMe</c>) whether the configured token works. Returns why it was rejected,
    /// or null when it is fine. An unreachable Telegram is no reason to stop: polling retries anyway.
    /// </summary>
    private static async Task<string?> CheckTelegramTokenAsync(string token)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        ValidationResult result;
        try
        {
            result = await BotTokenValidator.ValidateAsync(token, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            result = ValidationResult.Fail("api.telegram.org did not answer in time.", transient: true);
        }

        if (result.IsValid)
            return null;

        if (result.IsTransient)
        {
            AnsiConsole.MarkupLine(
                $"[yellow]The bot token could not be checked:[/] {Markup.Escape(result.Message ?? string.Empty)} " +
                "[dim]Starting anyway.[/]");
            return null;
        }

        return result.Message;
    }

    /// <summary>The settings after the assistant, or null when the user aborted.</summary>
    private static async Task<AppSettings?> RunSetupAssistantAsync(WebApplicationBuilder builder, AppSettings current)
    {
        var path = current.ResolveLocalConfigFile(builder.Environment.ContentRootPath);

        AnsiConsole.MarkupLine($"[dim]Configuration file:[/] {Markup.Escape(path)}");
        AnsiConsole.WriteLine();

        var config = await new SetupWizard(path, current).RunAsync();
        if (config is null)
            return null;

        ((IConfigurationRoot)builder.Configuration).Reload();
        return SettingsReader.Read(builder.Configuration);
    }

    /// <summary>
    /// A service or a container started by <c>docker compose up</c> has no console to ask on, so the
    /// missing keys are listed together with the two ways to fix them.
    /// </summary>
    private static void WriteConfigurationFailure(string failure, AppSettings appSettings, string contentRoot, string title = "Configuration incomplete")
    {
        var path = appSettings.ResolveLocalConfigFile(contentRoot);
        var inContainer = string.Equals(
            Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);

        var how = inContainer
            ? "  • ask everything interactively, the answer lands in the state volume:\n" +
              "      [bold]docker compose run --rm -it gitea-mirror-bot --setup[/]\n" +
              "  • or copy [bold].env.example[/] next to [bold]docker-compose.yaml[/] as [bold].env[/] and fill it in."
            : "  • ask everything interactively:\n" +
              "      [bold]dotnet run --project src/GiteaMirrorBot -- --setup[/]\n" +
              "  • or copy [bold]appsettings.example.json[/] to [bold]appsettings.local.json[/] and fill it in.";

        // A service, a container started without -it and a redirected stream have nobody to ask.
        var why = Console.IsInputRedirected
            ? "[dim]The assistant would ask for all of this, but it needs a terminal – this start has" +
              " none.[/]\n\n"
            : string.Empty;

        var body = new Markup(
            Markup.Escape(failure).Replace(Environment.NewLine, "\n") + "\n\n" +
            why + "[bold]Continue in one of two ways[/]\n" + how + "\n\n" +
            $"[dim]Local settings file:[/] {Markup.Escape(path)}");

        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Panel(body)
        {
            Header = new PanelHeader($"[bold red]{Markup.Escape(title)}[/]"),
            Border = BoxBorder.Rounded,
            Padding = new Padding(1, 0, 1, 0)
        });
        AnsiConsole.WriteLine();
    }

    private static void ConfigureWebHost(WebApplicationBuilder builder, AppSettings appSettings)
    {
        var urls = GetUrls(appSettings).ToArray();
        builder.WebHost.UseUrls(urls);
    }

    // ---------------------------------------------------------------- Services
    private static void ConfigureServices(WebApplicationBuilder builder, AppSettings appSettings)
    {
        builder.Services.AddGiteaMirrorBotServices(appSettings, builder.Environment.ContentRootPath);
        builder.Services.AddHostedService<BotHostedService>();
    }

    private static void ConfigureApp(WebApplication app)
    {
        app.MapWebhook();
    }

    // ---------------------------------------------------------------- Startup banner (TA-11)
    private static IEnumerable<string> GetUrls(AppSettings appSettings)
        => appSettings.Http.Urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string GetBaseUrl(AppSettings appSettings)
        => GetUrls(appSettings).First().TrimEnd('/');

    private static void WriteStartupBanner(AppSettings appSettings)
    {
        var baseUrl = GetBaseUrl(appSettings);
        var webhook = $"{baseUrl}{AppSettings.WebhookPath}";
        var apiKeyState = string.IsNullOrWhiteSpace(appSettings.Gitea.ApiKey) ? "MISSING" : "set (header x-api-key)";
        var target = appSettings.Telegram.TopicId > 0
            ? $"{appSettings.Telegram.GroupId} (topic {appSettings.Telegram.TopicId})"
            : appSettings.Telegram.GroupId.ToString();
        var approval = appSettings.Telegram.ApprovalEnabled
            ? $"on, {appSettings.Telegram.AdminChatIds.Count} admin chat(s)"
            : "off (stealth mode)";

        var lines = new Rows(
            new Markup($"[bold]Gitea webhook endpoint[/] : {Markup.Escape(webhook)}"),
            new Markup($"[bold]Status page[/]            : {Markup.Escape(baseUrl)}/"),
            new Markup($"[bold]Health check[/]           : {Markup.Escape(baseUrl)}/health"),
            new Markup($"[bold]Gitea base URL[/]         : {Markup.Escape(appSettings.Gitea.BaseUrl)}"),
            new Markup($"[bold]Gitea API key[/]          : {Markup.Escape(apiKeyState)}"),
            new Markup($"[bold]Target chat[/]            : {Markup.Escape(target)}"),
            new Markup($"[bold]New chats[/]              : {Markup.Escape(approval)}"));

        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Panel(lines)
        {
            Header = new PanelHeader($"[bold]{Markup.Escape(appSettings.Instance.Name)}[/]"),
            Border = BoxBorder.Rounded,
            Padding = new Padding(1, 0, 1, 0)
        });
        AnsiConsole.WriteLine();
    }
}

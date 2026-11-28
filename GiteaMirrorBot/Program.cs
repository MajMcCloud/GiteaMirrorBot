using GiteaMirrorBot;
using GiteaMirrorBot.Configuration;
using GiteaMirrorBot.Gitea;
using GiteaMirrorBot.Services;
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

        var appSettings = ServiceRegistration.ReadSettings(builder.Configuration);

        if (ShouldRunSetup(args, appSettings))
        {
            var configured = await RunSetupAssistantAsync(builder, appSettings);
            if (configured is null)
                return 1;

            appSettings = configured;
        }

        if (!appSettings.TryValidate(out var failure))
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
    /// <c>--setup</c> always runs the assistant, <c>--no-setup</c> never. Without a switch it starts
    /// on its own as soon as the configuration is incomplete and somebody is sitting at a console.
    /// </summary>
    private static bool ShouldRunSetup(IReadOnlyList<string> args, AppSettings appSettings)
    {
        if (args.Contains("--no-setup", StringComparer.OrdinalIgnoreCase))
            return false;

        if (args.Contains("--setup", StringComparer.OrdinalIgnoreCase))
            return true;

        return !Console.IsInputRedirected && !appSettings.TryValidate(out _);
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
        return ServiceRegistration.ReadSettings(builder.Configuration);
    }

    /// <summary>
    /// A service or a container started by <c>docker compose up</c> has no console to ask on, so the
    /// missing keys are listed together with the two ways to fix them.
    /// </summary>
    private static void WriteConfigurationFailure(string failure, AppSettings appSettings, string contentRoot)
    {
        var path = appSettings.ResolveLocalConfigFile(contentRoot);
        var inContainer = string.Equals(
            Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);

        var how = inContainer
            ? "  • ask everything interactively, the answer lands in the state volume:\n" +
              "      [bold]docker compose run --rm -it gitea-mirror-bot --setup[/]\n" +
              "  • or copy [bold].env.example[/] next to [bold]docker-compose.yaml[/] as [bold].env[/] and fill it in."
            : "  • ask everything interactively:\n" +
              "      [bold]dotnet run --project GiteaMirrorBot -- --setup[/]\n" +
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
            Header = new PanelHeader("[bold red]Configuration incomplete[/]"),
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
        // Forms are created by TelegramBotBase (not by DI) -> publish composition root once.
        app.Services.GetRequiredService<BotServices>().Publish();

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

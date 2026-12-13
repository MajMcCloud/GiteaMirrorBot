using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Core.Gitea;
using GiteaMirrorBot.Telegram.Notifications;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace GiteaMirrorBot.Web;

/// <summary>
/// HTTP endpoint Gitea can post its notifications to (TA-11).
///   GET  /                    -> "the bot is running" (HTML in a browser, JSON otherwise)
///   GET  /health              -> liveness
///   POST /api/gitea/webhook   -> GiteaNotification { title, message, type, timestamp }
/// No authentication – the application runs locally (decision O-5).
/// </summary>
public static class GiteaWebhookEndpoint
{
    public static void MapWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost(AppSettings.WebhookPath, async (GiteaNotification payload, NotificationRouter router, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            var log = loggerFactory.CreateLogger("GiteaWebhook");

            log.LogInformation(
                "Gitea Mirror notification received: title={Title}, type={Type}, time={Timestamp}",
                payload.Title, payload.Type, payload.Timestamp);

            try
            {
                await router.RouteAsync(payload, ct);
                return Results.Ok(new { ok = true });
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Could not forward the Gitea Mirror notification.");
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        })
        .WithName("GiteaWebhook")
        .WithTags("Gitea");

        app.MapGet("/health", () => Results.Ok(new { ok = true, time = DateTime.UtcNow }))
            .WithName("Health")
            .WithTags("System");

        // Opening the port in a browser should show something useful instead of a 404.
        app.MapGet("/", (HttpRequest request, AppSettings settings, ChatRegistry registry) =>
                StatusPage.Respond(request, settings, registry))
            .WithName("Status")
            .WithTags("System");
    }
}

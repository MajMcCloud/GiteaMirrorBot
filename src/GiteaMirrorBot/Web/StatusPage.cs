using System.Net;
using System.Reflection;
using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using Microsoft.AspNetCore.Http;

namespace GiteaMirrorBot.Web;

/// <summary>
/// What the root URL answers with: a short "this bot is running" statement together with the
/// most important numbers of the current configuration. Browsers get a small page, everything
/// else gets the same data as JSON. No secrets in here – only the state of the settings.
/// </summary>
public static class StatusPage
{
    private static readonly DateTimeOffset StartedUtc = DateTimeOffset.UtcNow;

    private static readonly string Version = DescribeVersion();

    /// <summary>The SDK appends the git commit after a "+", which reads better in brackets.</summary>
    private static string DescribeVersion()
    {
        var assembly = typeof(StatusPage).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (string.IsNullOrWhiteSpace(informational))
            return assembly.GetName().Version?.ToString() ?? "dev";

        var plus = informational.IndexOf('+');
        if (plus < 0)
            return informational;

        var commit = informational[(plus + 1)..];
        return $"{informational[..plus]} ({commit[..Math.Min(7, commit.Length)]})";
    }

    /// <summary>HTML for a browser, JSON for every other client (curl, monitoring, …).</summary>
    public static IResult Respond(HttpRequest request, AppSettings settings, ChatRegistry registry)
    {
        var info = Collect(settings, registry);

        return WantsHtml(request)
            ? Results.Content(RenderHtml(info), "text/html; charset=utf-8")
            : Results.Json(info);
    }

    private static bool WantsHtml(HttpRequest request)
        => request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);

    private static StatusInfo Collect(AppSettings settings, ChatRegistry registry)
    {
        var uptime = DateTimeOffset.UtcNow - StartedUtc;

        return new StatusInfo(
            settings.Instance.Name,
            "running",
            Version,
            StartedUtc,
            Math.Round(uptime.TotalSeconds),
            FormatUptime(uptime),
            DescribeTarget(settings.Telegram),
            registry.Approved.Count,
            settings.Telegram.ApprovalEnabled ? "on" : "off (stealth mode)",
            settings.Gitea.BaseUrl,
            !string.IsNullOrWhiteSpace(settings.Gitea.ApiKey),
            AppSettings.WebhookPath,
            "/health");
    }

    private static string DescribeTarget(TelegramSettings telegram)
        => telegram.TopicId > 0
            ? $"{telegram.GroupId} (topic {telegram.TopicId})"
            : telegram.GroupId.ToString();

    private static string FormatUptime(TimeSpan uptime)
        => uptime.TotalDays >= 1
            ? $"{(int)uptime.TotalDays}d {uptime.Hours:00}h {uptime.Minutes:00}m"
            : uptime.TotalHours >= 1
                ? $"{(int)uptime.TotalHours}h {uptime.Minutes:00}m {uptime.Seconds:00}s"
                : $"{uptime.Minutes:00}m {uptime.Seconds:00}s";

    private static string RenderHtml(StatusInfo info)
    {
        var title = $"{info.Instance} – running";

        return
            "<!DOCTYPE html>\n" +
            "<html lang=\"en\">\n" +
            "<head>\n" +
            "<meta charset=\"utf-8\">\n" +
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n" +
            $"<title>{Encode(title)}</title>\n" +
            "<style>\n" +
            ":root{color-scheme:light dark;--bg:#f7f7f8;--fg:#16181d;--muted:#5d6470;--card:#fff;--line:#e3e5ea;--ok:#1a7f4b}" +
            "@media(prefers-color-scheme:dark){:root{--bg:#15171b;--fg:#e8eaee;--muted:#9aa2b1;--card:#1d2026;--line:#2c3038;--ok:#4ec98a}}" +
            "body{margin:0;padding:2.5rem 1rem;background:var(--bg);color:var(--fg);" +
            "font:16px/1.55 system-ui,-apple-system,\"Segoe UI\",Roboto,sans-serif}" +
            "main{max-width:34rem;margin:0 auto;padding:1.5rem 1.75rem;background:var(--card);" +
            "border:1px solid var(--line);border-radius:12px}" +
            "h1{margin:0 0 .25rem;font-size:1.4rem}" +
            ".status{display:flex;align-items:center;gap:.5rem;margin:0 0 1.5rem;color:var(--ok);font-weight:600}" +
            ".dot{width:.6rem;height:.6rem;border-radius:50%;background:var(--ok)}" +
            "dl{display:grid;grid-template-columns:auto 1fr;gap:.4rem 1rem;margin:0}" +
            "dt{color:var(--muted)}dd{margin:0;font-variant-numeric:tabular-nums}" +
            "footer{margin-top:1.5rem;padding-top:1rem;border-top:1px solid var(--line);color:var(--muted);font-size:.9rem}" +
            "a{color:inherit}code{font-family:ui-monospace,SFMono-Regular,Menlo,monospace}" +
            "</style>\n" +
            "</head>\n" +
            "<body>\n" +
            "<main>\n" +
            $"<h1>{Encode(info.Instance)}</h1>\n" +
            "<p class=\"status\"><span class=\"dot\"></span>Gitea Mirror Bot is running</p>\n" +
            "<dl>\n" +
            $"<dt>Uptime</dt><dd>{Encode(info.Uptime)}</dd>\n" +
            $"<dt>Since</dt><dd>{Encode(StartedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"))}</dd>\n" +
            $"<dt>Version</dt><dd>{Encode(info.Version)}</dd>\n" +
            $"<dt>Target chat</dt><dd>{Encode(info.TargetChat)}</dd>\n" +
            $"<dt>Released chats</dt><dd>{info.ReleasedChats}</dd>\n" +
            $"<dt>New chats</dt><dd>{Encode(info.Approval)}</dd>\n" +
            $"<dt>Gitea Mirror</dt><dd>{Encode(info.GiteaBaseUrl)}{(info.GiteaApiKeySet ? string.Empty : " (no API key)")}</dd>\n" +
            "</dl>\n" +
            "<footer>\n" +
            $"Webhook: <code>{Encode(info.WebhookPath)}</code><br>\n" +
            $"Health: <a href=\"{Encode(info.HealthPath)}\"><code>{Encode(info.HealthPath)}</code></a> &middot; " +
            "this page as JSON: <code>Accept: application/json</code>\n" +
            "</footer>\n" +
            "</main>\n" +
            "</body>\n" +
            "</html>\n";
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    public sealed record StatusInfo(
        string Instance,
        string State,
        string Version,
        DateTimeOffset StartedUtc,
        double UptimeSeconds,
        string Uptime,
        string TargetChat,
        int ReleasedChats,
        string Approval,
        string GiteaBaseUrl,
        bool GiteaApiKeySet,
        string WebhookPath,
        string HealthPath);
}

using System.Net;
using GiteaMirrorBot.Core.Common;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using System.Text.RegularExpressions;

namespace GiteaMirrorBot.Telegram;

/// <summary>
/// SA-06 – checks a Telegram bot token before the bot is started: first the shape (so an
/// obviously wrong value never leaves the machine), then <c>getMe</c> against the Telegram API.
/// </summary>
public static partial class BotTokenValidator
{
    /// <summary>Telegram tokens look like "8858556925:AAEgi…".</summary>
    [GeneratedRegex(@"^\d{6,13}:[A-Za-z0-9_-]{30,}$")]
    private static partial Regex TokenShape();

    public static async Task<ValidationResult> ValidateAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return ValidationResult.Fail("The token is empty.");

        token = token.Trim();

        if (!TokenShape().IsMatch(token))
            return ValidationResult.Fail(
                "That does not look like a Telegram bot token. Expected the form \"1234567890:AA...\" from @BotFather.");

        try
        {
            var client = new TelegramBotClient(token);
            var me = await client.GetMe(ct);

            return ValidationResult.Ok($"Token accepted – bot is @{me.Username} ({me.FirstName}).");
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == (int)HttpStatusCode.Unauthorized)
        {
            return ValidationResult.Fail("Telegram rejected the token (401 Unauthorized). Create a new one with @BotFather.");
        }
        catch (ApiRequestException ex)
        {
            return ValidationResult.Fail($"Telegram answered with an error: {ex.Message}");
        }
        catch (Exception ex) when (ex is RequestException or HttpRequestException or TaskCanceledException)
        {
            return ValidationResult.Fail($"api.telegram.org could not be reached: {ex.Message}", transient: true);
        }
    }
}

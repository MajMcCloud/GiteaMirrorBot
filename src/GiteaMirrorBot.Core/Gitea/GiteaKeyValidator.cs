using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using GiteaMirrorBot.Core.Common;

namespace GiteaMirrorBot.Core.Gitea;

/// <summary>
/// SA-06 – checks the Gitea API key against the mirror plugin before the bot starts.
/// <c>GET /api/github/repositories</c> is the cheapest authenticated endpoint (see
/// gitea-mirror-api.http).
/// </summary>
public static class GiteaKeyValidator
{
    public static async Task<ValidationResult> ValidateAsync(
        string? baseUrl,
        string? apiKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
            return ValidationResult.Fail("The Gitea Mirror URL is empty.");

        if (string.IsNullOrWhiteSpace(apiKey))
            return ValidationResult.Fail("The Gitea Mirror API key is empty.");

        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var baseUri)
            || baseUri.Scheme is not ("http" or "https"))
        {
            return ValidationResult.Fail("The Gitea Mirror URL must start with http:// or https://.");
        }

        var url = new Uri(baseUri, GiteaApiClient.RepositoriesEndpoint.TrimStart('/') + "?limit=1");

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation(GiteaApiClient.ApiKeyHeader, apiKey.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            return ValidationResult.Fail($"{baseUri} could not be reached: {ex.Message}", transient: true);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return ValidationResult.Fail($"Gitea Mirror rejected the API key (HTTP {(int)response.StatusCode}).");

            if (response.StatusCode == HttpStatusCode.NotFound)
                return ValidationResult.Fail(
                    $"{url} does not exist. Is this the URL of Gitea Mirror (not of Gitea itself)?");

            if (!response.IsSuccessStatusCode)
                return ValidationResult.Fail($"Gitea Mirror answered with HTTP {(int)response.StatusCode}.", transient: true);

            return ValidationResult.Ok($"Key accepted{CountSuffix(await response.Content.ReadAsStringAsync(ct))}.");
        }
    }

    /// <summary>Best effort: the answer is a JSON array of repositories.</summary>
    private static string CountSuffix(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Array
                ? $" – Gitea Mirror reports {doc.RootElement.GetArrayLength()} repository/repositories"
                : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}

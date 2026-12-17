using System.Text.RegularExpressions;
using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Core.Services;

/// <summary>
/// Uniform classification rules for SMTP and Gmail API error responses.
/// </summary>
public static partial class ErrorClassifier
{
    [GeneratedRegex(@"retry-?after\s*[:=]?\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex RetryAfterSecondsRegex();

    private static readonly string[] QuotaPhrases =
    [
        "5.4.5",
        "daily user sending limit exceeded",
        "daily sending quota exceeded",
        "dailylimitexceeded",
        "userratelimitexceeded",
        "sending limit exceeded",
        "quota exceeded",
        "too many emails per day",
        "storage or quota",
        "limit exceeded for today"
    ];

    private static readonly string[] AuthPhrases =
    [
        "5.7.8",
        "5.7.0",
        "authentication failed",
        "username and password not accepted",
        "invalid credentials",
        "invalid_grant",
        "badcredentials",
        "unauthorized",
        "token has been expired or revoked",
        "application-specific password required"
    ];

    private static readonly string[] RateLimitPhrases =
    [
        "4.7.0",
        "4.2.1",
        "4.4.2",
        "too many requests",
        "rate limit",
        "try again later",
        "temporarily deferred",
        "throttl"
    ];

    public static SendErrorCategory ClassifySmtpFailure(
        int? statusCode,
        string? enhancedStatusCode,
        string message,
        bool disconnectedAfterData = false)
    {
        if (disconnectedAfterData)
        {
            return SendErrorCategory.AmbiguousPostData;
        }

        var combined = $"{statusCode} {enhancedStatusCode} {message}".ToLowerInvariant();

        if (ContainsAny(combined, QuotaPhrases))
        {
            return SendErrorCategory.QuotaExceeded;
        }

        if (statusCode is 535 or 534 or 530 || ContainsAny(combined, AuthPhrases))
        {
            return SendErrorCategory.AuthenticationFailure;
        }

        if (statusCode is 421 or 429 || ContainsAny(combined, RateLimitPhrases))
        {
            return SendErrorCategory.RateLimited;
        }

        if (statusCode is 550 or 551 or 552 or 553 or 554)
        {
            // 552 with quota phrases was already caught above; remaining 550/553 are typically recipient rejections unless policy blocks
            if (enhancedStatusCode?.StartsWith("5.1.", StringComparison.Ordinal) == true ||
                combined.Contains("user unknown") ||
                combined.Contains("no such user") ||
                combined.Contains("recipient address rejected") ||
                statusCode is 551 or 553)
            {
                return SendErrorCategory.RecipientRejected;
            }

            if (combined.Contains("limit") || combined.Contains("quota"))
            {
                return SendErrorCategory.QuotaExceeded;
            }

            return SendErrorCategory.RecipientRejected;
        }

        if (statusCode is 450 or 451 or 452)
        {
            return SendErrorCategory.RateLimited;
        }

        return SendErrorCategory.TransientNetwork;
    }

    public static SendErrorCategory ClassifyHttpApiFailure(int httpStatusCode, string responseBody)
    {
        var combined = $"{httpStatusCode} {responseBody}".ToLowerInvariant();

        if (ContainsAny(combined, QuotaPhrases))
        {
            return SendErrorCategory.QuotaExceeded;
        }

        if (httpStatusCode == 401 || ContainsAny(combined, AuthPhrases))
        {
            return SendErrorCategory.AuthenticationFailure;
        }

        if (httpStatusCode == 429 || ContainsAny(combined, RateLimitPhrases))
        {
            return SendErrorCategory.RateLimited;
        }

        if (httpStatusCode == 400)
        {
            return SendErrorCategory.RecipientRejected;
        }

        if (httpStatusCode >= 500)
        {
            return SendErrorCategory.TransientNetwork;
        }

        return SendErrorCategory.InvalidConfiguration;
    }

    public static TimeSpan? ExtractRetryAfter(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        var match = RetryAfterSecondsRegex().Match(message);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var seconds) && seconds > 0)
        {
            return TimeSpan.FromSeconds(Math.Min(seconds, 300));
        }

        return null;
    }

    public static bool ShouldTripCircuitBreakerImmediately(SendErrorCategory category) =>
        category is SendErrorCategory.QuotaExceeded or SendErrorCategory.AuthenticationFailure;

    public static bool IsRetryableTransient(SendErrorCategory category) =>
        category is SendErrorCategory.TransientNetwork or SendErrorCategory.RateLimited;

    private static bool ContainsAny(string haystack, string[] needles)
    {
        foreach (var needle in needles)
        {
            if (haystack.Contains(needle, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

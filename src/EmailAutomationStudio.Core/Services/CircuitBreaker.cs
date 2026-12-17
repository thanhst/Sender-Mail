using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Core.Services;

/// <summary>
/// Protects campaigns from hammering providers after quota, auth, or sustained rate-limit errors.
/// </summary>
public sealed class CircuitBreaker
{
    private readonly object _sync = new();
    private readonly int _consecutiveRateLimitThreshold;
    private int _consecutiveRateLimits;

    public CircuitBreaker(int consecutiveRateLimitThreshold = 3)
    {
        _consecutiveRateLimitThreshold = Math.Max(1, consecutiveRateLimitThreshold);
    }

    public bool IsTripped { get; private set; }
    public SendErrorCategory TrippedCategory { get; private set; } = SendErrorCategory.None;
    public string? TripReason { get; private set; }
    public string? SmtpCode { get; private set; }

    public void RecordSuccess()
    {
        lock (_sync)
        {
            _consecutiveRateLimits = 0;
        }
    }

    public bool EvaluateFailure(SendResult result)
    {
        lock (_sync)
        {
            if (IsTripped)
            {
                return true;
            }

            if (ErrorClassifier.ShouldTripCircuitBreakerImmediately(result.ErrorCategory))
            {
                TripLocked(result.ErrorCategory, result.ErrorMessage ?? result.ErrorCategory.ToString(), result.SmtpResponseCode);
                return true;
            }

            if (result.ErrorCategory == SendErrorCategory.RateLimited)
            {
                _consecutiveRateLimits++;
                if (_consecutiveRateLimits >= _consecutiveRateLimitThreshold)
                {
                    TripLocked(
                        SendErrorCategory.RateLimited,
                        $"Provider rate limit triggered {_consecutiveRateLimits} consecutive times: {result.ErrorMessage}",
                        result.SmtpResponseCode);
                    return true;
                }
            }
            else
            {
                _consecutiveRateLimits = 0;
            }

            return false;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            IsTripped = false;
            TrippedCategory = SendErrorCategory.None;
            TripReason = null;
            SmtpCode = null;
            _consecutiveRateLimits = 0;
        }
    }

    private void TripLocked(SendErrorCategory category, string reason, string? smtpCode)
    {
        IsTripped = true;
        TrippedCategory = category;
        TripReason = reason;
        SmtpCode = smtpCode;
    }
}

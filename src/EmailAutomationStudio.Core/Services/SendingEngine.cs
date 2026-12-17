using System.Diagnostics;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;
using Microsoft.Extensions.Logging;

namespace EmailAutomationStudio.Core.Services;

/// <summary>
/// Asynchronous sequential campaign sending engine with Pause, Resume, safe Stop, Dry Run,
/// SQLite transaction-level persistence, and Circuit Breaker integration.
/// </summary>
public sealed class SendingEngine
{
    private readonly ICampaignQueueStore _queueStore;
    private readonly IRecipientRepository _recipientRepository;
    private readonly IEmailProviderFactory _providerFactory;
    private readonly TemplateRenderer _templateRenderer;
    private readonly AttachmentValidator _attachmentValidator;
    private readonly ILogger<SendingEngine> _logger;

    private volatile bool _isPaused;
    private volatile bool _stopRequested;
    private TaskCompletionSource<bool>? _pauseResumeTcs;
    private readonly object _controlLock = new();

    public SendingEngine(
        ICampaignQueueStore queueStore,
        IRecipientRepository recipientRepository,
        IEmailProviderFactory providerFactory,
        TemplateRenderer templateRenderer,
        AttachmentValidator attachmentValidator,
        ILogger<SendingEngine> logger)
    {
        _queueStore = queueStore;
        _recipientRepository = recipientRepository;
        _providerFactory = providerFactory;
        _templateRenderer = templateRenderer;
        _attachmentValidator = attachmentValidator;
        _logger = logger;
    }

    public bool IsPaused => _isPaused;
    public bool IsStopRequested => _stopRequested;

    public void Pause()
    {
        lock (_controlLock)
        {
            if (_isPaused)
            {
                return;
            }

            _isPaused = true;
            _pauseResumeTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public void ResumeFromPause()
    {
        lock (_controlLock)
        {
            if (!_isPaused)
            {
                return;
            }

            _isPaused = false;
            _pauseResumeTcs?.TrySetResult(true);
            _pauseResumeTcs = null;
        }
    }

    /// <summary>
    /// Requests a graceful stop. Does not abort the active SMTP transaction; stops before starting the next recipient.
    /// </summary>
    public void RequestStop()
    {
        lock (_controlLock)
        {
            _stopRequested = true;
            _isPaused = false;
            _pauseResumeTcs?.TrySetResult(false);
            _pauseResumeTcs = null;
        }
    }

    public void ResetControls()
    {
        lock (_controlLock)
        {
            _stopRequested = false;
            _isPaused = false;
            _pauseResumeTcs?.TrySetResult(false);
            _pauseResumeTcs = null;
        }
    }

    public async Task<SendResult> SendTestEmailAsync(
        ProviderProfile profile,
        EmailMessageSpec testMessage,
        CancellationToken cancellationToken = default)
    {
        await using var provider = _providerFactory.CreateProvider(profile.ProviderType);
        return await provider.SendAsync(profile, testMessage, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CampaignProgressSnapshot> RunCampaignAsync(
        Campaign campaign,
        ProviderProfile profile,
        IReadOnlyList<Recipient> targetRecipients,
        IProgress<CampaignProgressSnapshot>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var items = targetRecipients.Select(r => new CampaignItem
        {
            CampaignId = campaign.Id,
            RecipientId = r.Id,
            RecipientEmail = r.EmailAddress,
            Status = CampaignItemStatus.Pending
        }).ToList();

        campaign.Status = CampaignStatus.Running;
        campaign.StartedAt ??= DateTimeOffset.UtcNow;

        await _queueStore.CreateCampaignWithItemsAsync(campaign, items, cancellationToken).ConfigureAwait(false);
        return await ExecuteQueueAsync(campaign, profile, targetRecipients, progress, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CampaignProgressSnapshot> ResumeCampaignAsync(
        string campaignId,
        ProviderProfile profile,
        IProgress<CampaignProgressSnapshot>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var campaign = await _queueStore.GetCampaignAsync(campaignId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Campaign '{campaignId}' was not found.");

        // Recover any orphaned Sending rows from a prior crash into Unknown before resuming
        var recovered = await _queueStore.RecoverOrphanedSendingItemsAsync(campaignId, cancellationToken).ConfigureAwait(false);
        if (recovered > 0)
        {
            await _queueStore.AppendLogAsync(new CampaignLogEntry
            {
                CampaignId = campaignId,
                Level = "Warning",
                EventType = "CrashRecovery",
                Message = $"Recovered {recovered} orphaned 'Sending' item(s) to 'Unknown'. Manual confirmation is required before retrying them."
            }, cancellationToken).ConfigureAwait(false);
        }

        campaign.Status = CampaignStatus.Running;
        campaign.StopReason = null;
        await _queueStore.UpdateCampaignStatusAsync(campaignId, CampaignStatus.Running, null, null, cancellationToken).ConfigureAwait(false);

        var allRecipients = await _recipientRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return await ExecuteQueueAsync(campaign, profile, allRecipients, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task<CampaignProgressSnapshot> ExecuteQueueAsync(
        Campaign campaign,
        ProviderProfile profile,
        IReadOnlyList<Recipient> knownRecipients,
        IProgress<CampaignProgressSnapshot>? progress,
        CancellationToken cancellationToken)
    {
        ResetControls();
        var stopwatch = Stopwatch.StartNew();
        var circuitBreaker = new CircuitBreaker();
        var recipientMap = knownRecipients.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);

        var suppressedSet = (await _recipientRepository.GetSuppressionListAsync(cancellationToken).ConfigureAwait(false))
            .Select(s => s.NormalizedEmail)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        await using var provider = _providerFactory.CreateProvider(profile.ProviderType);
        var resumableItems = await _queueStore.GetResumableItemsAsync(campaign.Id, cancellationToken).ConfigureAwait(false);

        int sentInBatch = 0;
        var maxBatch = campaign.MaxBatchLimit > 0 ? campaign.MaxBatchLimit : int.MaxValue;
        string? lastEvent = "Campaign started";

        var initialSnapshot = await BuildSnapshotAsync(campaign.Id, CampaignStatus.Running, stopwatch.Elapsed, sentInBatch, lastEvent, null, cancellationToken).ConfigureAwait(false);
        progress?.Report(initialSnapshot);

        foreach (var item in resumableItems)
        {
            if (_stopRequested || cancellationToken.IsCancellationRequested)
            {
                await MarkRemainingCancelledAsync(campaign.Id, resumableItems, item.Id, cancellationToken).ConfigureAwait(false);
                lastEvent = "Stopped safely by user";
                await _queueStore.UpdateCampaignStatusAsync(campaign.Id, CampaignStatus.Stopped, lastEvent, null, CancellationToken.None).ConfigureAwait(false);
                return await BuildSnapshotAsync(campaign.Id, CampaignStatus.Stopped, stopwatch.Elapsed, sentInBatch, lastEvent, null, CancellationToken.None).ConfigureAwait(false);
            }

            if (_isPaused)
            {
                await _queueStore.UpdateCampaignStatusAsync(campaign.Id, CampaignStatus.Paused, "Paused by user", null, cancellationToken).ConfigureAwait(false);
                progress?.Report(await BuildSnapshotAsync(campaign.Id, CampaignStatus.Paused, stopwatch.Elapsed, sentInBatch, "Paused by user", null, cancellationToken).ConfigureAwait(false));
                await WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);

                if (_stopRequested || cancellationToken.IsCancellationRequested)
                {
                    await MarkRemainingCancelledAsync(campaign.Id, resumableItems, item.Id, cancellationToken).ConfigureAwait(false);
                    await _queueStore.UpdateCampaignStatusAsync(campaign.Id, CampaignStatus.Stopped, "Stopped while paused", null, CancellationToken.None).ConfigureAwait(false);
                    return await BuildSnapshotAsync(campaign.Id, CampaignStatus.Stopped, stopwatch.Elapsed, sentInBatch, "Stopped while paused", null, CancellationToken.None).ConfigureAwait(false);
                }

                await _queueStore.UpdateCampaignStatusAsync(campaign.Id, CampaignStatus.Running, null, null, cancellationToken).ConfigureAwait(false);
            }

            if (sentInBatch >= maxBatch)
            {
                lastEvent = $"Reached configured sending limit ({maxBatch}).";
                await _queueStore.UpdateCampaignStatusAsync(campaign.Id, CampaignStatus.Paused, lastEvent, null, cancellationToken).ConfigureAwait(false);
                return await BuildSnapshotAsync(campaign.Id, CampaignStatus.Paused, stopwatch.Elapsed, sentInBatch, lastEvent, null, cancellationToken).ConfigureAwait(false);
            }

            if (!recipientMap.TryGetValue(item.RecipientId, out var recipient))
            {
                await SkipItemAsync(item, SendErrorCategory.InvalidConfiguration, "Recipient record no longer exists.", cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (suppressedSet.Contains(EmailValidator.Normalize(recipient.EmailAddress)) || recipient.IsSuppressed)
            {
                await SkipItemAsync(item, SendErrorCategory.Suppressed, "Recipient is on the suppression / opt-out list.", cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!EmailValidator.IsValidEmail(recipient.EmailAddress))
            {
                await SkipItemAsync(item, SendErrorCategory.InvalidConfiguration, "Invalid email address format.", cancellationToken).ConfigureAwait(false);
                continue;
            }

            var attachments = _attachmentValidator.Inspect(
                campaign.GlobalAttachments,
                recipient.AttachmentPaths,
                profile.MaxAttachmentSizeMb);

            if (!attachments.AllExist)
            {
                await SkipItemAsync(
                    item,
                    SendErrorCategory.AttachmentMissing,
                    $"Missing attachment(s): {string.Join(", ", attachments.MissingPaths)}",
                    cancellationToken).ConfigureAwait(false);
                continue;
            }

            // Duplicate prevention guard: atomically transition Pending (or confirmed Unknown) -> Sending in SQLite
            var claimed = await _queueStore.TryMarkItemSendingAsync(campaign.Id, item.Id, cancellationToken).ConfigureAwait(false);
            if (!claimed)
            {
                _logger.LogWarning("Skipping item {ItemId} ({Email}) because it was already claimed or accepted.", item.Id, item.RecipientEmail);
                continue;
            }

            var message = _templateRenderer.RenderMessage(
                campaign,
                recipient,
                attachments.Files.Select(f => f.Path).ToArray());

            SendResult result;
            if (campaign.IsDryRun)
            {
                result = SendResult.Ok($"dryrun-{Guid.NewGuid():N}", "250-DRYRUN", isDryRun: true);
            }
            else
            {
                // Execute send WITHOUT passing user stop cancellation mid-flight so active SMTP DATA transaction completes safely
                result = await SendWithBoundedRetriesAsync(provider, profile, message, item, CancellationToken.None).ConfigureAwait(false);
            }

            item.AttemptCount++;
            item.UpdatedAt = DateTimeOffset.UtcNow;

            if (result.Accepted)
            {
                item.Status = CampaignItemStatus.Accepted;
                item.ProviderMessageId = result.ProviderMessageId;
                item.LastSmtpCode = result.SmtpResponseCode;
                item.LastErrorCategory = SendErrorCategory.None;
                item.LastErrorMessage = null;
                item.SentAt = DateTimeOffset.UtcNow;
                item.IsUnknownConfirmedForRetry = false;
                sentInBatch++;
                circuitBreaker.RecordSuccess();

                await _queueStore.UpdateItemOutcomeAsync(item, CancellationToken.None).ConfigureAwait(false);
                lastEvent = $"{(campaign.IsDryRun ? "[DryRun] " : string.Empty)}Accepted: {item.RecipientEmail}";
                await _queueStore.AppendLogAsync(new CampaignLogEntry
                {
                    CampaignId = campaign.Id,
                    RecipientId = item.RecipientId,
                    RecipientEmail = item.RecipientEmail,
                    Level = "Information",
                    EventType = campaign.IsDryRun ? "DryRunAccepted" : "Accepted",
                    Status = CampaignItemStatus.Accepted,
                    SmtpCode = result.SmtpResponseCode,
                    Message = lastEvent
                }, CancellationToken.None).ConfigureAwait(false);
            }
            else if (result.IsAmbiguousOutcome)
            {
                item.Status = CampaignItemStatus.Unknown;
                item.LastSmtpCode = result.SmtpResponseCode;
                item.LastErrorCategory = SendErrorCategory.AmbiguousPostData;
                item.LastErrorMessage = result.ErrorMessage;
                item.IsUnknownConfirmedForRetry = false;

                await _queueStore.UpdateItemOutcomeAsync(item, CancellationToken.None).ConfigureAwait(false);
                lastEvent = $"Unknown outcome (requires manual check): {item.RecipientEmail} — {result.ErrorMessage}";
                await _queueStore.AppendLogAsync(new CampaignLogEntry
                {
                    CampaignId = campaign.Id,
                    RecipientId = item.RecipientId,
                    RecipientEmail = item.RecipientEmail,
                    Level = "Warning",
                    EventType = "AmbiguousOutcome",
                    Status = CampaignItemStatus.Unknown,
                    SmtpCode = result.SmtpResponseCode,
                    Message = lastEvent
                }, CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                item.Status = CampaignItemStatus.Failed;
                item.LastSmtpCode = result.SmtpResponseCode;
                item.LastErrorCategory = result.ErrorCategory;
                item.LastErrorMessage = result.ErrorMessage;

                await _queueStore.UpdateItemOutcomeAsync(item, CancellationToken.None).ConfigureAwait(false);
                lastEvent = $"Failed ({result.SmtpResponseCode ?? result.ErrorCategory.ToString()}): {item.RecipientEmail} — {result.ErrorMessage}";
                await _queueStore.AppendLogAsync(new CampaignLogEntry
                {
                    CampaignId = campaign.Id,
                    RecipientId = item.RecipientId,
                    RecipientEmail = item.RecipientEmail,
                    Level = "Error",
                    EventType = "SendFailed",
                    Status = CampaignItemStatus.Failed,
                    SmtpCode = result.SmtpResponseCode,
                    Message = lastEvent
                }, CancellationToken.None).ConfigureAwait(false);

                if (circuitBreaker.EvaluateFailure(result))
                {
                    var haltReason = $"Circuit Breaker tripped ({circuitBreaker.TrippedCategory}): {circuitBreaker.TripReason}";
                    await _queueStore.UpdateCampaignStatusAsync(campaign.Id, CampaignStatus.HaltedByCircuitBreaker, haltReason, null, CancellationToken.None).ConfigureAwait(false);
                    await _queueStore.AppendLogAsync(new CampaignLogEntry
                    {
                        CampaignId = campaign.Id,
                        Level = "Critical",
                        EventType = "CircuitBreakerTripped",
                        SmtpCode = circuitBreaker.SmtpCode,
                        Message = haltReason
                    }, CancellationToken.None).ConfigureAwait(false);

                    var haltSnap = await BuildSnapshotAsync(campaign.Id, CampaignStatus.HaltedByCircuitBreaker, stopwatch.Elapsed, sentInBatch, haltReason, haltReason, CancellationToken.None).ConfigureAwait(false);
                    progress?.Report(haltSnap);
                    return haltSnap;
                }
            }

            progress?.Report(await BuildSnapshotAsync(campaign.Id, CampaignStatus.Running, stopwatch.Elapsed, sentInBatch, lastEvent, null, CancellationToken.None).ConfigureAwait(false));

            if (!_stopRequested && campaign.SendIntervalMs > 0 && !campaign.IsDryRun)
            {
                try
                {
                    await Task.Delay(campaign.SendIntervalMs, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    _stopRequested = true;
                }
            }
        }

        await _queueStore.UpdateCampaignStatusAsync(campaign.Id, CampaignStatus.Completed, null, DateTimeOffset.UtcNow, CancellationToken.None).ConfigureAwait(false);
        var doneSnap = await BuildSnapshotAsync(campaign.Id, CampaignStatus.Completed, stopwatch.Elapsed, sentInBatch, "Campaign completed", null, CancellationToken.None).ConfigureAwait(false);
        progress?.Report(doneSnap);
        return doneSnap;
    }

    private async Task<SendResult> SendWithBoundedRetriesAsync(
        IEmailProvider provider,
        ProviderProfile profile,
        EmailMessageSpec message,
        CampaignItem item,
        CancellationToken cancellationToken)
    {
        var maxRetries = Math.Clamp(profile.MaxTransientRetries, 0, 5);
        SendResult lastResult = SendResult.Fail(SendErrorCategory.TransientNetwork, "No attempt executed.");

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            if (_stopRequested)
            {
                return lastResult;
            }

            lastResult = await provider.SendAsync(profile, message, cancellationToken).ConfigureAwait(false);

            // Never retry accepted, ambiguous post-DATA, quota/auth, or permanent recipient rejections
            if (lastResult.Accepted || lastResult.IsAmbiguousOutcome || !ErrorClassifier.IsRetryableTransient(lastResult.ErrorCategory))
            {
                return lastResult;
            }

            if (attempt < maxRetries)
            {
                var delay = lastResult.RetryAfter ?? TimeSpan.FromMilliseconds(Math.Min(15_000, 500 * Math.Pow(2, attempt)));
                await _queueStore.AppendLogAsync(new CampaignLogEntry
                {
                    CampaignId = item.CampaignId,
                    RecipientId = item.RecipientId,
                    RecipientEmail = item.RecipientEmail,
                    Level = "Warning",
                    EventType = "TransientRetry",
                    SmtpCode = lastResult.SmtpResponseCode,
                    Message = $"Transient error ({lastResult.ErrorCategory}); retrying in {delay.TotalSeconds:0.#}s (attempt {attempt + 1}/{maxRetries}): {lastResult.ErrorMessage}"
                }, cancellationToken).ConfigureAwait(false);

                await provider.ResetSessionAsync(cancellationToken).ConfigureAwait(false);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }

        return lastResult;
    }

    private async Task SkipItemAsync(CampaignItem item, SendErrorCategory category, string reason, CancellationToken cancellationToken)
    {
        item.Status = CampaignItemStatus.Skipped;
        item.LastErrorCategory = category;
        item.LastErrorMessage = reason;
        item.UpdatedAt = DateTimeOffset.UtcNow;
        await _queueStore.UpdateItemOutcomeAsync(item, cancellationToken).ConfigureAwait(false);
        await _queueStore.AppendLogAsync(new CampaignLogEntry
        {
            CampaignId = item.CampaignId,
            RecipientId = item.RecipientId,
            RecipientEmail = item.RecipientEmail,
            Level = "Warning",
            EventType = "Skipped",
            Status = CampaignItemStatus.Skipped,
            Message = reason
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task MarkRemainingCancelledAsync(
        string campaignId,
        IReadOnlyList<CampaignItem> items,
        string startingItemId,
        CancellationToken cancellationToken)
    {
        var mark = false;
        foreach (var item in items)
        {
            if (item.Id == startingItemId)
            {
                mark = true;
            }

            if (mark && item.Status == CampaignItemStatus.Pending)
            {
                item.Status = CampaignItemStatus.Cancelled;
                item.LastErrorCategory = SendErrorCategory.Cancelled;
                item.LastErrorMessage = "Cancelled when campaign stopped.";
                item.UpdatedAt = DateTimeOffset.UtcNow;
                await _queueStore.UpdateItemOutcomeAsync(item, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task WaitIfPausedAsync(CancellationToken cancellationToken)
    {
        Task? waitTask;
        lock (_controlLock)
        {
            waitTask = _pauseResumeTcs?.Task;
        }

        if (waitTask is not null)
        {
            await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<CampaignProgressSnapshot> BuildSnapshotAsync(
        string campaignId,
        CampaignStatus status,
        TimeSpan elapsed,
        int sentInSession,
        string? lastEvent,
        string? circuitBreakerReason,
        CancellationToken cancellationToken)
    {
        var items = await _queueStore.GetCampaignItemsAsync(campaignId, cancellationToken).ConfigureAwait(false);
        int pending = 0, sending = 0, accepted = 0, failed = 0, skipped = 0, cancelled = 0, unknown = 0;
        foreach (var it in items)
        {
            switch (it.Status)
            {
                case CampaignItemStatus.Pending: pending++; break;
                case CampaignItemStatus.Sending: sending++; break;
                case CampaignItemStatus.Accepted: accepted++; break;
                case CampaignItemStatus.Failed: failed++; break;
                case CampaignItemStatus.Skipped: skipped++; break;
                case CampaignItemStatus.Cancelled: cancelled++; break;
                case CampaignItemStatus.Unknown: unknown++; break;
            }
        }

        TimeSpan? eta = null;
        if (sentInSession > 0 && pending > 0 && elapsed.TotalSeconds > 0.2)
        {
            var secondsPerEmail = elapsed.TotalSeconds / sentInSession;
            eta = TimeSpan.FromSeconds(secondsPerEmail * pending);
        }

        return new CampaignProgressSnapshot(
            campaignId,
            status,
            items.Count,
            pending,
            sending,
            accepted,
            failed,
            skipped,
            cancelled,
            unknown,
            elapsed,
            eta,
            lastEvent,
            circuitBreakerReason);
    }
}

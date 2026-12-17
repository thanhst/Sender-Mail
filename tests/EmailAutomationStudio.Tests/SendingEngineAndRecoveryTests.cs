using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Tests;

public sealed class SendingEngineAndRecoveryTests
{
    [Fact]
    public async Task DailyQuota550_5_4_5_TripsCircuitBreakerImmediately_AndAllowsResumeLater()
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();

        var recipients = Enumerable.Range(1, 5)
            .Select(i => new Recipient { EmailAddress = $"user{i}@example.com", CustomerName = $"User {i}" })
            .ToList();
        await sandbox.RecipientRepository.UpsertManyAsync(recipients);

        var profile = ProviderProfile.CreateMockPreset();
        profile.SendIntervalMs = 0;
        await sandbox.ProfileRepository.UpsertAsync(profile);

        sandbox.MockProvider.CustomSendHandler = (msg, attempt) =>
        {
            if (attempt == 2)
            {
                return Task.FromResult(SendResult.Fail(
                    SendErrorCategory.QuotaExceeded,
                    "550 5.4.5 Daily user sending limit exceeded.",
                    "550",
                    "5.4.5"));
            }

            return Task.FromResult(SendResult.Ok($"id-{attempt}", "250"));
        };

        var campaign = new Campaign
        {
            Name = "Quota Test",
            ProfileId = profile.Id,
            SenderEmail = profile.EmailAddress,
            SubjectSnapshot = "Hello {{CustomerName}}",
            BodyTextSnapshot = "Body",
            IsHtml = false,
            SendIntervalMs = 0
        };

        var snap = await sandbox.Engine.RunCampaignAsync(campaign, profile, recipients);

        Assert.Equal(CampaignStatus.HaltedByCircuitBreaker, snap.CampaignStatus);
        Assert.Equal(1, snap.AcceptedCount);
        Assert.Equal(1, snap.FailedCount);
        Assert.Equal(3, snap.PendingCount); // Immediately stopped; never attempted recipients 3..5
        Assert.Single(sandbox.MockProvider.SentMessages);

        // Once quota resets, user resumes campaign; Accepted #1 is NOT re-sent, remaining Pending #3..#5 complete
        sandbox.MockProvider.CustomSendHandler = null;
        var resumed = await sandbox.Engine.ResumeCampaignAsync(campaign.Id, profile);
        Assert.Equal(CampaignStatus.Completed, resumed.CampaignStatus);
        Assert.Equal(4, resumed.AcceptedCount); // #1 (prior) + #3, #4, #5
        Assert.Equal(4, sandbox.MockProvider.SentMessages.Count);
    }

    [Fact]
    public async Task AuthenticationFailure535_TripsCircuitBreakerImmediately()
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();

        var recipients = Enumerable.Range(1, 3)
            .Select(i => new Recipient { EmailAddress = $"auth{i}@example.com" })
            .ToList();
        await sandbox.RecipientRepository.UpsertManyAsync(recipients);

        var profile = ProviderProfile.CreateMockPreset();
        profile.SendIntervalMs = 0;
        sandbox.MockProvider.CustomSendHandler = (_, _) =>
            Task.FromResult(SendResult.Fail(SendErrorCategory.AuthenticationFailure, "535 5.7.8 Username and Password not accepted.", "535"));

        var campaign = new Campaign
        {
            Name = "Auth Test",
            ProfileId = profile.Id,
            SenderEmail = profile.EmailAddress,
            SubjectSnapshot = "Hi",
            BodyTextSnapshot = "Body",
            IsHtml = false,
            SendIntervalMs = 0
        };

        var snap = await sandbox.Engine.RunCampaignAsync(campaign, profile, recipients);
        Assert.Equal(CampaignStatus.HaltedByCircuitBreaker, snap.CampaignStatus);
        Assert.Equal(1, snap.FailedCount);
        Assert.Equal(2, snap.PendingCount);
    }

    [Fact]
    public async Task TransientPreDataRetriesBoundedly_WhilePostDataDisconnectMarksUnknownWithoutRetry()
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();

        var r1 = new Recipient { EmailAddress = "transient@example.com" };
        var r2 = new Recipient { EmailAddress = "ambiguous@example.com" };
        await sandbox.RecipientRepository.UpsertManyAsync(new[] { r1, r2 });

        var profile = ProviderProfile.CreateMockPreset();
        profile.SendIntervalMs = 0;
        profile.MaxTransientRetries = 2;

        int r1Calls = 0;
        int r2Calls = 0;
        sandbox.MockProvider.CustomSendHandler = (msg, _) =>
        {
            if (msg.RecipientEmail == r1.EmailAddress)
            {
                r1Calls++;
                return Task.FromResult(r1Calls == 1
                    ? SendResult.Fail(SendErrorCategory.TransientNetwork, "Connection reset before DATA")
                    : SendResult.Ok("recovered-r1", "250"));
            }

            r2Calls++;
            return Task.FromResult(SendResult.Ambiguous("Connection dropped after DATA '.' before 250 OK"));
        };

        var campaign = new Campaign
        {
            Name = "Disconnect Test",
            ProfileId = profile.Id,
            SenderEmail = profile.EmailAddress,
            SubjectSnapshot = "Hi",
            BodyTextSnapshot = "Body",
            IsHtml = false,
            SendIntervalMs = 0
        };

        var snap = await sandbox.Engine.RunCampaignAsync(campaign, profile, new[] { r1, r2 });
        Assert.Equal(2, r1Calls); // Retried once and succeeded
        Assert.Equal(1, r2Calls); // NEVER auto-retried on Unknown
        Assert.Equal(1, snap.AcceptedCount);
        Assert.Equal(1, snap.UnknownCount);
    }

    [Fact]
    public async Task PauseResume_AndSafeStop_PreserveActualState()
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();

        var recipients = Enumerable.Range(1, 6)
            .Select(i => new Recipient { EmailAddress = $"ctrl{i}@example.com" })
            .ToList();
        await sandbox.RecipientRepository.UpsertManyAsync(recipients);

        var profile = ProviderProfile.CreateMockPreset();
        profile.SendIntervalMs = 0;

        var firstSentSignal = new TaskCompletionSource<bool>();
        sandbox.MockProvider.CustomSendHandler = async (msg, attempt) =>
        {
            if (attempt == 1)
            {
                firstSentSignal.TrySetResult(true);
            }
            await Task.Delay(40);
            return SendResult.Ok($"id-{attempt}");
        };

        var campaign = new Campaign
        {
            Name = "Controls Test",
            ProfileId = profile.Id,
            SenderEmail = profile.EmailAddress,
            SubjectSnapshot = "Sub",
            BodyTextSnapshot = "Body",
            IsHtml = false,
            SendIntervalMs = 0
        };

        var runTask = sandbox.Engine.RunCampaignAsync(campaign, profile, recipients);
        await firstSentSignal.Task;

        sandbox.Engine.Pause();
        await Task.Delay(120);
        Assert.True(sandbox.MockProvider.SentMessages.Count < 6);

        sandbox.Engine.ResumeFromPause();
        await Task.Delay(80);
        sandbox.Engine.RequestStop();

        var snap = await runTask;
        Assert.Equal(CampaignStatus.Stopped, snap.CampaignStatus);
        Assert.True(snap.AcceptedCount >= 1);
        Assert.Equal(6, snap.AcceptedCount + snap.CancelledCount);
    }

    [Fact]
    public async Task CrashRecovery_MarksOrphanedSendingAsUnknown_AndPreventsDuplicateSend()
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();

        var rAccepted = new Recipient { EmailAddress = "already@example.com" };
        var rCrashed = new Recipient { EmailAddress = "crashed@example.com" };
        var rPending = new Recipient { EmailAddress = "pending@example.com" };
        await sandbox.RecipientRepository.UpsertManyAsync(new[] { rAccepted, rCrashed, rPending });

        var profile = ProviderProfile.CreateMockPreset();
        profile.SendIntervalMs = 0;

        var campaign = new Campaign
        {
            Name = "Crash Recovery",
            ProfileId = profile.Id,
            SenderEmail = profile.EmailAddress,
            SubjectSnapshot = "Sub",
            BodyTextSnapshot = "Body",
            IsHtml = false,
            Status = CampaignStatus.Running,
            SendIntervalMs = 0
        };

        await sandbox.QueueStore.CreateCampaignWithItemsAsync(campaign, new[]
        {
            new CampaignItem { CampaignId = campaign.Id, RecipientId = rAccepted.Id, RecipientEmail = rAccepted.EmailAddress, Status = CampaignItemStatus.Accepted, ProviderMessageId = "prev-1" },
            new CampaignItem { CampaignId = campaign.Id, RecipientId = rCrashed.Id, RecipientEmail = rCrashed.EmailAddress, Status = CampaignItemStatus.Sending },
            new CampaignItem { CampaignId = campaign.Id, RecipientId = rPending.Id, RecipientEmail = rPending.EmailAddress, Status = CampaignItemStatus.Pending }
        });

        // Duplicate insert with same (CampaignId, RecipientId) must be blocked by UNIQUE constraint
        var claimedAccepted = await sandbox.QueueStore.TryMarkItemSendingAsync(campaign.Id,
            (await sandbox.QueueStore.GetCampaignItemsAsync(campaign.Id)).Single(x => x.RecipientId == rAccepted.Id).Id);
        Assert.False(claimedAccepted);

        var snap = await sandbox.Engine.ResumeCampaignAsync(campaign.Id, profile);

        Assert.Equal(CampaignStatus.Completed, snap.CampaignStatus);
        Assert.Equal(2, snap.AcceptedCount); // rAccepted (prior) + rPending (newly sent)
        Assert.Equal(1, snap.UnknownCount); // rCrashed became Unknown, NOT re-sent automatically
        Assert.Single(sandbox.MockProvider.SentMessages);
        Assert.Equal(rPending.EmailAddress, sandbox.MockProvider.SentMessages.Single().RecipientEmail);
    }
}

using System.Text.Json;
using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Options;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using Moq;

namespace JIssWeb.Model.Api.Tests;

public sealed class DiscussionReminderGateTests(ContentModerationFixture fx) : IClassFixture<ContentModerationFixture>
{
    private static ForumContentModerationOptions Settings(bool enabled = true) =>
        new() { Enabled = true, RemindersEnabled = enabled };

    [Theory]
    [InlineData(true, "personal_attack")]
    [InlineData(true, "heated_language")]
    [InlineData(false, "personal_attack")]
    public async Task Classifier_only_enables_mild_categories_on_request_and_never_forwards_private_reasons(bool enabled, string kind)
    {
        var llm = new Mock<ILlmChatClient>();
        var config = new Mock<IAgentLlmConfigResolver>();
        config.Setup(c => c.ResolveProfileAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResolvedLlmProfile("profile", "stub", "test-only", "http://localhost", "test", true));
        llm.Setup(c => c.CompleteAsync(It.IsAny<LlmChatRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(JsonSerializer.Serialize(new { verdict = kind, confidence = 0.93, reason = "private upstream text" }));
        var classifier = new LlmContentModerator(fx.Client,
            new OptionsStub<MongoSettings>(new() { DatabaseName = fx.DatabaseName }),
            config.Object, llm.Object, new OptionsStub<ForumContentModerationOptions>(Settings(enabled)),
            NullLogger<LlmContentModerator>.Instance);
        var decision = await classifier.ClassifyAsync("标题", "只发送本文");
        Assert.Equal(enabled ? kind : "ok", decision.Verdict);
        Assert.Null(decision.Reason);
        var call = Assert.Single(llm.Invocations);
        var input = Assert.IsType<LlmChatRequest>(call.Arguments[0]);
        Assert.Equal(enabled, input.SystemPrompt.Contains(kind));
        Assert.Equal("标题：标题\n正文：只发送本文", input.UserPrompt);
    }

    [Theory]
    [InlineData("personal_attack", 0.99)]
    [InlineData("heated_language", 0.90)]
    [InlineData("heated_language", 0.83)]
    public async Task A_mild_finding_cannot_enter_the_deletion_queue(string kind, double confidence)
    {
        await fx.ClearAsync();
        var opts = Settings();
        opts.AutoHideVerdicts.Add(kind);
        fx.Moderator.Verdict = new ModerationVerdict(kind, confidence, "do not retain");
        var calls = fx.Moderator.Calls;
        var result = await fx.CreateGate(opts).EvaluateAsync(ContentModerationFixture.Request());
        Assert.Equal(calls + 1, fx.Moderator.Calls);
        Assert.Equal("published", result.State);
        Assert.False(result.Enqueued);
        Assert.Null(result.Verdict);
        Assert.Equal(confidence >= 0.9, result.Reminder is not null);
        Assert.Equal(0, await fx.Queue().CountDocumentsAsync(FilterDefinition<ForumModerationQueueRecord>.Empty));
    }

    [Theory]
    [InlineData("personal_attack", 0.9)]
    [InlineData("heated_language", 1)]
    public async Task Reminders_require_both_switches_and_a_valid_threshold(string kind, double confidence)
    {
        await fx.ClearAsync();
        fx.Moderator.Verdict = new ModerationVerdict(kind, confidence, "模型原文", "profile");
        var request = ContentModerationFixture.Request();
        var options = Settings();
        var gate = fx.CreateGate(options);
        var decision = await gate.EvaluateAsync(request);
        var ticket = Assert.IsType<DiscussionReminderTicket>(decision.Reminder);
        Assert.Equal(kind, ticket.Kind);
        Assert.Equal(confidence, ticket.Confidence);
        Assert.NotEmpty(ticket.Id);
        Assert.True(ticket.Pending);
        Assert.Null((await fx.CreateGate(Settings(false)).EvaluateAsync(request)).Reminder);
        options.Enabled = false;
        Assert.Null((await gate.EvaluateAsync(request)).Reminder);
        options.Enabled = true;
        options.ReminderConfidence = 1.1;
        Assert.Null((await gate.EvaluateAsync(request)).Reminder);
    }

    [Theory]
    [InlineData(0.89)]
    [InlineData(-1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    public async Task Uncertain_scores_are_not_actionable(double confidence)
    {
        await fx.ClearAsync();
        fx.Moderator.Verdict = new ModerationVerdict("heated_language", confidence, null);
        var decision = await fx.CreateGate(Settings()).EvaluateAsync(ContentModerationFixture.Request());
        Assert.Null(decision.Reminder);
        Assert.Equal("published", decision.State);
        Assert.False(decision.Enqueued);
    }

    [Theory]
    [InlineData("{\"verdict\":\"personal_attack\",\"confidence\":3}")]
    [InlineData("{\"verdict\":\"heated_language\",\"confidence\":-1}")]
    [InlineData("{\"verdict\":\"ok\",\"verdict\":\"personal_attack\",\"confidence\":1}")]
    [InlineData("{\"verdict\":\"personal_attack\",\"confidence\":0.1,\"confidence\":1}")]
    [InlineData("not-json {\"verdict\":\"heated_language\",\"confidence\":1}")]
    public void Malformed_outputs_never_become_author_reminders(string raw)
    {
        Assert.Equal("ok", LlmContentModerator.Parse(raw, allowReminders: true).Verdict);
    }

    [Fact]
    public async Task Severe_findings_and_timeouts_keep_their_disposition()
    {
        await fx.ClearAsync();
        var settings = Settings();
        var gate = fx.CreateGate(settings);
        fx.Moderator.Verdict = new ModerationVerdict("spam", 0.97, "广告");
        var severe = await gate.EvaluateAsync(ContentModerationFixture.Request());
        Assert.Null(severe.Reminder);
        Assert.True(severe.Enqueued);
        Assert.Equal("pending_review", severe.State);
        settings.TimeoutMs = 5;
        fx.Moderator.DelayMs = 200;
        fx.Moderator.Verdict = new ModerationVerdict("personal_attack", 0.99, null);
        var slow = await gate.EvaluateAsync(ContentModerationFixture.Request());
        Assert.Null(slow.Reminder);
        Assert.Equal("published", slow.State);
    }

    [Fact]
    public async Task A_classifier_ignoring_cancellation_cannot_deliver_a_late_reminder()
    {
        await fx.ClearAsync();
        var classifier = new Mock<IContentModerator>();
        classifier.Setup(c => c.ClassifyAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await Task.Delay(120);
                return new ModerationVerdict("personal_attack", 1, null);
            });
        var settings = Settings();
        settings.TimeoutMs = 15;
        var gate = new ContentModerationGate(fx.Client,
            new OptionsStub<MongoSettings>(new() { DatabaseName = fx.DatabaseName }),
            classifier.Object, new OptionsStub<ForumContentModerationOptions>(settings),
            NullLogger<ContentModerationGate>.Instance);
        var result = await gate.EvaluateAsync(ContentModerationFixture.Request());
        Assert.Null(result.Reminder);
        Assert.Equal("published", result.State);
    }

    [Fact]
    public async Task Concurrent_content_shares_the_last_available_classification()
    {
        await fx.ClearAsync();
        await fx.SeedDailyCallsAsync(5);
        var opts = Settings();
        opts.DailyLlmCallCap = 6;
        fx.Moderator.Verdict = new ModerationVerdict("personal_attack", 0.96, null);
        var calls = fx.Moderator.Calls;
        await Task.WhenAll(Enumerable.Range(0, 25).Select(i =>
            fx.CreateGate(opts).EvaluateAsync(ContentModerationFixture.Request("race-" + i))));
        Assert.Equal(6, (await fx.DailyCalls().Find(FilterDefinition<ForumModerationDailyCallRecord>.Empty).SingleAsync()).Count);
        Assert.Equal(calls + 1, fx.Moderator.Calls);
    }
}

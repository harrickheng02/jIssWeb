using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Options;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.Logging;
using Moq;

namespace JIssWeb.Model.Api.Tests;

public class ArenaConfessionPrivacyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Static_fallback_does_not_log_private_identity_or_upstream_error_text(bool configured)
    {
        var logger = new Mock<ILogger<LlmArenaConfessionGenerator>>();
        var client = new Mock<ILlmChatClient>();
        client.Setup(c => c.CompleteAsync(It.IsAny<LlmChatRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("private request details"));
        var generator = new LlmArenaConfessionGenerator(client.Object, new StubLlmConfigResolver(),
            new OptionsStub<ArenaRevealOptions>(new ArenaRevealOptions()), logger.Object);
        var persona = new AgentPersonaRecord { AgentUserId = "private-target", LlmProfileId = configured ? "stub" : null };
        var result = await generator.GenerateAsync(persona);
        Assert.Equal(ArenaConfessionGeneration.StaticFallback, result.Source);
        client.Verify(c => c.CompleteAsync(It.IsAny<LlmChatRequest>(), It.IsAny<CancellationToken>()),
            Times.Exactly(configured ? 3 : 0));
        var log = Assert.Single(logger.Invocations, call => call.Method.Name == "Log");
        Assert.DoesNotContain("private", log.Arguments[2].ToString());
        Assert.Null(log.Arguments[3]);
    }
}

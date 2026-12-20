using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.Options;

namespace JIssWeb.Model.Api.Services;

public sealed class ForumPostRateLimitService : IForumPostRateLimitService
{
    private readonly IForumRateLimitBackend _backend;
    private readonly IOptions<ForumPostRateLimitOptions> _postOpts;
    private readonly IOptions<ForumRateLimitOptions> _rateLimitOpts;
    private readonly IOptions<ForumBehaviorSignalsOptions> _behaviorOpts;

    public ForumPostRateLimitService(
        IForumRateLimitBackend backend,
        IOptions<ForumPostRateLimitOptions> postOpts,
        IOptions<ForumRateLimitOptions> rateLimitOpts,
        IOptions<ForumBehaviorSignalsOptions> behaviorOpts)
    {
        _backend = backend;
        _postOpts = postOpts;
        _rateLimitOpts = rateLimitOpts;
        _behaviorOpts = behaviorOpts;
    }

    public async Task<bool> IsPostCreateRateLimitedAsync(string sub, string clientIp, bool isAgent = false, bool isNewAccount = false)
    {
        if (isAgent)
        {
            var (max, keys) = PostConfig(sub, clientIp, isAgent: true);
            return await AnyExceedsAsync(keys, max);
        }

        var normalMax = _postOpts.Value.MaxPosts;
        var subMax = EffectiveHumanSubMax(normalMax, isNewAccount, _behaviorOpts.Value.NewAccountMaxPosts);
        var window = _postOpts.Value.WindowSeconds;
        if (await _backend.WouldExceedAsync($"post:{sub}", subMax, window))
            return true;
        return await _backend.WouldExceedAsync($"post:ip:{clientIp}", normalMax, window);
    }

    public async Task RecordSuccessfulPostCreateAsync(string sub, string clientIp, bool isAgent = false)
    {
        var (_, keys) = PostConfig(sub, clientIp, isAgent);
        foreach (var key in keys)
            await _backend.RecordAsync(key, _postOpts.Value.WindowSeconds);
    }

    public async Task<bool> IsReplyCreateRateLimitedAsync(string sub, string clientIp, bool isAgent = false, bool isNewAccount = false)
    {
        if (isAgent)
        {
            var (max, keys) = ReplyConfig(sub, clientIp, isAgent: true);
            return await AnyExceedsAsync(keys, max);
        }

        var normalMax = _postOpts.Value.MaxReplies;
        var subMax = EffectiveHumanSubMax(normalMax, isNewAccount, _behaviorOpts.Value.NewAccountMaxReplies);
        var window = _postOpts.Value.WindowSeconds;
        if (await _backend.WouldExceedAsync($"reply:{sub}", subMax, window))
            return true;
        return await _backend.WouldExceedAsync($"reply:ip:{clientIp}", normalMax, window);
    }

    public async Task RecordSuccessfulReplyCreateAsync(string sub, string clientIp, bool isAgent = false)
    {
        var (_, keys) = ReplyConfig(sub, clientIp, isAgent);
        foreach (var key in keys)
            await _backend.RecordAsync(key, _postOpts.Value.WindowSeconds);
    }

    private (int max, IEnumerable<string> keys) PostConfig(string sub, string clientIp, bool isAgent)
    {
        if (isAgent)
        {
            var max = _postOpts.Value.MaxPosts * _rateLimitOpts.Value.AgentPostMultiplier;
            return (max, [$"agent:post:{sub}"]);
        }
        return (_postOpts.Value.MaxPosts, [$"post:{sub}", $"post:ip:{clientIp}"]);
    }

    private (int max, IEnumerable<string> keys) ReplyConfig(string sub, string clientIp, bool isAgent)
    {
        if (isAgent)
        {
            var max = _postOpts.Value.MaxReplies * _rateLimitOpts.Value.AgentPostMultiplier;
            return (max, [$"agent:reply:{sub}"]);
        }
        return (_postOpts.Value.MaxReplies, [$"reply:{sub}", $"reply:ip:{clientIp}"]);
    }

    private int EffectiveHumanSubMax(int normalMax, bool isNewAccount, int configuredNewMax)
    {
        if (!isNewAccount || !_behaviorOpts.Value.NewAccountQuotaEnabled)
            return normalMax;
        return Math.Min(normalMax, Math.Max(0, configuredNewMax));
    }

    private async Task<bool> AnyExceedsAsync(IEnumerable<string> keys, int max)
    {
        foreach (var key in keys)
        {
            if (await _backend.WouldExceedAsync(key, max, _postOpts.Value.WindowSeconds))
                return true;
        }
        return false;
    }
}

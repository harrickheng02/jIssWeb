using System.Text.Json.Serialization;
using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Options;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Authorization;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Controllers;

[ApiController, Route("api/forum/admin/agent-access")]
[Authorize(Policy = AccountTypeClaim.HumanPolicy), RequireForumAdmin]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminAgentAccessController(IMongoClient client, IOptions<MongoSettings> options,
    IAgentUserInternalClient issuer) : ControllerBase
{
    private readonly IMongoCollection<AgentPersonaRecord> _personas = client.GetDatabase(options.Value.DatabaseName)
        .GetCollection<AgentPersonaRecord>(AgentMongoSetup.PersonasCollectionName);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var rows = await _personas.Find(p => p.Id == p.AgentUserId)
            .SortBy(p => p.PersonaId)
            .Project(p => new { p.AgentUserId, p.PersonaId, p.Nickname, p.State, p.ExternalAccess })
            .ToListAsync(ct);
        // 旧文档没有 ExternalAccess 字段，Mongo 表达式中的 missing 不等于 null。
        return Ok(ApiResult.Ok(rows.Select(p => new
        {
            p.AgentUserId, p.PersonaId, p.Nickname, p.State,
            Enabled = p.ExternalAccess?.Digest is not null,
            Version = p.ExternalAccess?.Version ?? ExternalAgentAccess.InitialVersion,
            ChangedAtUtc = p.ExternalAccess?.ChangedAtUtc,
        })));
    }

    [HttpPost("{agentUserId}/issue")]
    public Task<IActionResult> Issue(string agentUserId, CredentialRequest input, CancellationToken ct)
        => ChangeAsync(agentUserId, input, requiresKey: false, revoke: false, ct);

    [HttpPost("{agentUserId}/rotate")]
    public Task<IActionResult> Rotate(string agentUserId, CredentialRequest input, CancellationToken ct)
        => ChangeAsync(agentUserId, input, requiresKey: true, revoke: false, ct);

    [HttpPost("{agentUserId}/revoke")]
    public Task<IActionResult> Revoke(string agentUserId, CredentialRequest input, CancellationToken ct)
        => ChangeAsync(agentUserId, input, requiresKey: true, revoke: true, ct);

    private async Task<IActionResult> ChangeAsync(string id, CredentialRequest input, bool requiresKey, bool revoke,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.ExpectedVersion))
            return BadRequest(ApiResult.Fail("请先核对凭证状态", "INVALID_VERSION"));

        var person = await _personas.Find(p => p.Id == id && p.AgentUserId == id)
            .Project(p => new { p.PersonaId, p.State, p.ExternalAccess }).FirstOrDefaultAsync(ct);
        if (person is null) return NotFound(ApiResult.Fail("未找到指定智能体", "AGENT_NOT_FOUND"));
        var current = person.ExternalAccess;
        if ((current?.Version ?? ExternalAgentAccess.InitialVersion) != input.ExpectedVersion ||
            (current?.Digest is not null) != requiresKey) return Changed();

        if (!revoke)
        {
            if (person.State != AgentPersonaState.Active)
                return Conflict(ApiResult.Fail("仅活跃智能体可接入", "AGENT_INACTIVE"));
            // 人设可由旧管理接口手工绑定。必须向唯一的签发方确认确为可用的 Agent。
            try
            {
                var token = await issuer.MintAccessTokenAsync(id, ct);
                if (token is null || token.AgentUserId != id || string.IsNullOrWhiteSpace(token.Token))
                    return Conflict(ApiResult.Fail("智能体账号不可用", "AGENT_UNAVAILABLE"));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException
                or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
            {
                return StatusCode(503, ApiResult.Fail("暂时无法核对智能体账号", "AGENT_SERVICE_UNAVAILABLE"));
            }
        }

        var secret = revoke ? null : ExternalAgentAccess.CreateSecret();
        var access = new ExternalAgentAccess
        {
            ChangedBy = User.GetUserId(),
            Digest = secret is null ? null : ExternalAgentAccess.DigestOf(secret),
        };
        var f = Builders<AgentPersonaRecord>.Filter;
        var filter = f.Where(p => p.Id == id && p.AgentUserId == id && p.PersonaId == person.PersonaId);
        if (!revoke) filter &= f.Eq(p => p.State, AgentPersonaState.Active);
        filter &= current is null ? f.Eq(p => p.ExternalAccess, null) : f.Eq(p => p.ExternalAccess!.Version, current.Version);
        var result = await _personas.UpdateOneAsync(filter,
            Builders<AgentPersonaRecord>.Update.Set(p => p.ExternalAccess, access), cancellationToken: ct);
        if (result.ModifiedCount != 1) return Changed();
        return Ok(ApiResult.Ok(new CredentialReceipt(access.Version, access.ChangedAtUtc, !revoke, secret)));
    }

    private ConflictObjectResult Changed() => Conflict(ApiResult.Fail("凭证状态已变化，请刷新后核对", "CREDENTIAL_CHANGED"));

    public sealed record CredentialRequest(string? ExpectedVersion);
    private sealed record CredentialReceipt(string Version, DateTime ChangedAtUtc, bool Enabled,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Credential);
}

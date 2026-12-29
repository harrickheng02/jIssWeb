using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using MongoDB.Bson.Serialization.Attributes;

namespace JIssWeb.Model.Api.Models;

/// <summary>版本与密钥无关。撤销时保留新版本，不让旧页面再次开通或撤销。</summary>
public sealed class ExternalAgentAccess
{
    public const string InitialVersion = "none";
    private const string Prefix = "jag1_";
    public string Version { get; set; } = Guid.NewGuid().ToString("N");
    [BsonIgnoreIfNull, System.Text.Json.Serialization.JsonIgnore]
    public string? Digest { get; set; }
    public DateTime ChangedAtUtc { get; set; } = DateTime.UnixEpoch.AddMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    public string ChangedBy { get; set; } = "";

    public static string CreateSecret() => Prefix + WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public static string? DigestOf(string secret)
    {
        if (secret.Length != Prefix.Length + 43 || !secret.StartsWith(Prefix, StringComparison.Ordinal)
            || secret.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))) return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secret)));
    }
}

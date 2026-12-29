namespace JIssWeb.Model.Api.Models;

public interface IForumPostInteraction
{
    string Id { get; set; }
    string PostId { get; set; }
    string UserSubId { get; set; }
    DateTime CreatedAtUtc { get; set; }
}

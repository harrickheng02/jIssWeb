using JIssWeb.Model.Api.Models;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Mongo;

internal static class ForumPostFilters
{
    // Public and moderation endpoints must see the same result as a missing
    // document while a private confession waits for the reveal job.
    internal static FilterDefinition<ForumPostRecord> ByForumId(string id) =>
        Builders<ForumPostRecord>.Filter.Where(x => x.Id == id && x.State != ForumContentStates.ArenaPending);

    internal static FilterDefinition<ForumPostRecord> Published() =>
        Builders<ForumPostRecord>.Filter.Eq(x => x.State, ForumContentStates.Published);

    internal static FilterDefinition<ForumReplyRecord> ReplyPublished() =>
        Builders<ForumReplyRecord>.Filter.Eq(x => x.State, ForumContentStates.Published);

    // A visibility-changing decision must settle its parent counter before
    // another writer can hide, show, edit or delete this same reply.
    internal static FilterDefinition<ForumReplyRecord> ReplyCountSettled()
    {
        var filter = Builders<ForumReplyRecord>.Filter;
        return filter.Eq(x => x.PendingReviewCounts, null) | filter.Size(x => x.PendingReviewCounts!, 0);
    }
}

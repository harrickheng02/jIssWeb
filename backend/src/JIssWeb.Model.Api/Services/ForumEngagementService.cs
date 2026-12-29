using System.Linq.Expressions;
using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

public sealed class ForumEngagementService
{
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly IMongoCollection<ForumPostLikeRecord> _likes;
    private readonly IMongoCollection<ForumPostFavoriteRecord> _favorites;
    private readonly ForumEngagementLikeCountCache _likeCountCache;
    private readonly ILogger<ForumEngagementService> _logger;

    public ForumEngagementService(
        IMongoClient mongoClient,
        IOptions<MongoSettings> mongoOptions,
        ForumEngagementLikeCountCache likeCountCache,
        ILogger<ForumEngagementService> logger)
    {
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _likes = db.GetCollection<ForumPostLikeRecord>(ForumMongoSetup.LikesCollectionName);
        _favorites = db.GetCollection<ForumPostFavoriteRecord>(ForumMongoSetup.FavoritesCollectionName);
        _likeCountCache = likeCountCache;
        _logger = logger;
    }

    public async Task RemoveAllForPostAsync(string postId)
    {
        await _likeCountCache.RemoveLikeCountAsync(postId);
        await _likes.DeleteManyAsync(x => x.PostId == postId);
        await _favorites.DeleteManyAsync(x => x.PostId == postId);
    }

    public async Task<(HashSet<string> Liked, HashSet<string> Favorited)> GetEngagementSetsAsync(
        IReadOnlyList<string> postIds,
        string userSubId)
    {
        if (postIds.Count == 0)
            return (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));

        var liked = await GetLikedAsync(postIds, userSubId);

        var inFav = Builders<ForumPostFavoriteRecord>.Filter.In(x => x.PostId, postIds);
        var favFilter = inFav & Builders<ForumPostFavoriteRecord>.Filter.Eq(x => x.UserSubId, userSubId);
        var fav = (await _favorites.Find(favFilter).Project(x => x.PostId).ToListAsync()).ToHashSet(StringComparer.Ordinal);

        return (liked, fav);
    }

    internal async Task<HashSet<string>> GetLikedAsync(IReadOnlyList<string> postIds, string userSubId,
        CancellationToken ct = default)
    {
        var filter = Builders<ForumPostLikeRecord>.Filter;
        var mine = filter.In(x => x.PostId, postIds) & filter.Eq(x => x.UserSubId, userSubId);
        return (await _likes.Find(mine).Project(x => x.PostId).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
    }

    private static FilterDefinition<ForumPostRecord> PublicPost(string postId) =>
        ForumPostFilters.Published() & Builders<ForumPostRecord>.Filter.Eq(p => p.Id, postId);

    public async Task<PostEngagementSnapshot?> GetSnapshotAsync(string postId, string userSubId)
    {
        var post = await _posts.Find(PublicPost(postId)).Project(p => new { p.LikeCount, p.FavoriteCount })
            .FirstOrDefaultAsync();
        if (post is null) return null;
        var liked = await _likes.Find(x => x.PostId == postId && x.UserSubId == userSubId).AnyAsync();
        var favorited = await _favorites.Find(x => x.PostId == postId && x.UserSubId == userSubId).AnyAsync();
        var snap = new PostEngagementSnapshot(post.LikeCount, post.FavoriteCount, liked, favorited);
        await _likeCountCache.SetLikeCountAsync(postId, snap.LikeCount);
        return snap;
    }

    public Task<PostEngagementSnapshot?> LikeAsync(string postId, string userSubId) =>
        ChangeAsync(_likes, postId, userSubId, true, p => p.LikeCount, p => p.PendingLikeCount);

    public Task<PostEngagementSnapshot?> UnlikeAsync(string postId, string userSubId) =>
        ChangeAsync(_likes, postId, userSubId, false, p => p.LikeCount, p => p.PendingLikeCount);

    public Task<PostEngagementSnapshot?> FavoriteAsync(string postId, string userSubId) =>
        ChangeAsync(_favorites, postId, userSubId, true, p => p.FavoriteCount, p => p.PendingFavoriteCount);

    public Task<PostEngagementSnapshot?> UnfavoriteAsync(string postId, string userSubId) =>
        ChangeAsync(_favorites, postId, userSubId, false, p => p.FavoriteCount, p => p.PendingFavoriteCount);

    private async Task<PostEngagementSnapshot?> ChangeAsync<T>(
        IMongoCollection<T> relations, string postId, string userSubId, bool adding,
        Expression<Func<ForumPostRecord, int>> counter, Expression<Func<ForumPostRecord, string?>> marker)
        where T : class, IForumPostInteraction, new()
    {
        var visible = PublicPost(postId);
        if (!await _posts.Find(visible).AnyAsync()) return null;

        T? changed;
        if (adding)
        {
            var entry = new T
            {
                Id = ObjectId.GenerateNewId().ToString(), PostId = postId,
                UserSubId = userSubId, CreatedAtUtc = DateTime.UtcNow,
            };
            changed = await TryInsertAsync(relations, entry) ? entry : null;
        }
        else
        {
            changed = await relations.FindOneAndDeleteAsync(x => x.PostId == postId && x.UserSubId == userSubId);
        }

        // 单节点 MongoDB 不能跨集合提交事务。先写关系，再按公开条件登记本次核对。
        // 点赞、收藏各自只允许最新的统计写回，旧请求不能覆盖或撤销后来的核对。
        var ticket = ObjectId.GenerateNewId().ToString();
        var field = new ExpressionFieldDefinition<ForumPostRecord, string?>(marker);
        var updates = Builders<ForumPostRecord>.Update;
        var mine = Builders<ForumPostRecord>.Filter.Eq(x => x.Id, postId)
            & Builders<ForumPostRecord>.Filter.Eq(field, ticket);
        async Task<bool> SaveTotalAsync(FilterDefinition<ForumPostRecord> condition)
        {
            var count = checked((int)await relations.CountDocumentsAsync(x => x.PostId == postId,
                new CountOptions { MaxTime = TimeSpan.FromSeconds(10) }));
            var saved = await _posts.UpdateOneAsync(mine & condition, updates.Set(counter, count).Unset(field));
            return saved.MatchedCount > 0;
        }

        async Task CompensateAsync(T entry)
        {
            await UndoAsync(relations, entry, adding);
            // 计数落库和读取响应之间可能发生下架。按补偿后的真实关系重新计数，
            // 仍用同一类标记保护并发写入。此处不读取或返回非公开内容。
            var exists = Builders<ForumPostRecord>.Filter.Eq(p => p.Id, postId);
            if ((await _posts.UpdateOneAsync(exists, updates.Set(field, ticket))).MatchedCount == 0) return;
            try
            {
                await SaveTotalAsync(exists);
            }
            catch
            {
                await _posts.UpdateOneAsync(mine, updates.Unset(field));
                throw;
            }
            await _likeCountCache.RemoveLikeCountAsync(postId);
        }

        var claimed = false;
        var accepted = false;
        try
        {
            claimed = (await _posts.UpdateOneAsync(visible, updates.Set(field, ticket))).MatchedCount > 0;
            if (claimed)
            {
                accepted = await SaveTotalAsync(visible);
                if (!accepted)
                {
                    // 同帖的另一请求可能也因下架而未提交。失去标记本身不能证明已成功。
                    var released = await _posts.UpdateOneAsync(mine, updates.Unset(field));
                    accepted = released.MatchedCount == 0;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to synchronize {Collection} for post {PostId}",
                relations.CollectionNamespace.CollectionName, postId);
            try
            {
                var owned = (await _posts.UpdateOneAsync(mine, updates.Unset(field))).MatchedCount > 0;
                if (changed is not null && (!claimed || owned || !await _posts.Find(visible).AnyAsync()))
                    await CompensateAsync(changed);
            }
            catch (Exception undoError)
            {
                _logger.LogError(undoError, "Failed to compensate {Collection} for post {PostId}",
                    relations.CollectionNamespace.CollectionName, postId);
            }
            throw;
        }

        if (accepted && await GetSnapshotAsync(postId, userSubId) is { } snapshot) return snapshot;
        if (changed is not null) await CompensateAsync(changed);
        return null;
    }

    private static async Task<bool> TryInsertAsync<T>(IMongoCollection<T> relations, T entry)
    {
        try
        {
            await relations.InsertOneAsync(entry);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000)
        {
            return false;
        }
    }

    private async Task UndoAsync<T>(IMongoCollection<T> relations, T entry, bool adding)
        where T : IForumPostInteraction
    {
        if (adding)
        {
            // 只撤回本次新建的记录，避免删掉另一次请求重新建立的关系。
            await relations.DeleteOneAsync(x => x.Id == entry.Id);
        }
        else if (await _posts.Find(p => p.Id == entry.PostId).AnyAsync())
        {
            // 恢复原编号和时间。其他请求已重新收藏时，唯一索引保留较新的记录。
            await TryInsertAsync(relations, entry);
        }
    }

    private sealed record FavoriteLookup(DateTime CreatedAtUtc, ForumPostRecord[] Posts);
    internal sealed record FavoritePost(ForumPostRecord Post, DateTime FavoritedAtUtc);

    internal async Task<(IReadOnlyList<FavoritePost> Items, int TotalCount)> ListFavoritePostsAsync(
        string userSubId, int page, int pageSize, CancellationToken ct)
    {
        // 从本人的收藏索引顺序出发。先剔除失效和非公开关联，再对同一结果计数与分页。
        // 只读查询不删除关联，重新公开后保留最初的收藏时间。
        var scope = new EmptyPipelineDefinition<FavoritePost>();
        var result = await _favorites.Aggregate(new AggregateOptions { MaxTime = TimeSpan.FromSeconds(10) })
            .Match(f => f.UserSubId == userSubId)
            .SortByDescending(f => f.CreatedAtUtc).ThenByDescending(f => f.Id)
            .Lookup<ForumPostFavoriteRecord, ForumPostRecord, FavoriteLookup>(
                _posts, f => f.PostId, p => p.Id, joined => joined.Posts)
            .Match(f => f.Posts.Any(p => p.State == ForumContentStates.Published))
            .Project(f => new FavoritePost(f.Posts[0], f.CreatedAtUtc))
            .Project<FavoritePost>(Builders<FavoritePost>.Projection.Exclude(f => f.Post.Body))
            .Facet(
                AggregateFacet.Create("items", scope.Skip((page - 1) * pageSize).Limit(pageSize)),
                AggregateFacet.Create("total", scope.Count()))
            .SingleAsync(ct);

        var items = result.Facets[0].Output<FavoritePost>();
        var total = result.Facets[1].Output<AggregateCountResult>().SingleOrDefault()?.Count ?? 0;
        return (items, checked((int)total));
    }
}

public sealed record PostEngagementSnapshot(int LikeCount, int FavoriteCount, bool LikedByMe, bool FavoritedByMe);

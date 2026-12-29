using System.Security.Claims;
using JIssWeb.Common;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Controllers;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace JIssWeb.Model.Api.Tests;

[Collection("ArenaSkills")]
public class ArenaSkillsControllerTests(ArenaSkillsIntegrationFixture fx)
{
    private static ClaimsPrincipal Principal(string sub)
    {
        var id = new ClaimsIdentity();
        id.AddClaim(new Claim("sub", sub));
        id.AddClaim(new Claim("userId", sub));
        return new ClaimsPrincipal(id);
    }

    private ArenaSkillsController Controller(ClaimsPrincipal user)
    {
        var ctrl = new ArenaSkillsController(fx.CreateService(), Moq.Mock.Of<IForumBlockedWordFilter>(),
            Moq.Mock.Of<IForumPostRateLimitService>(), Moq.Mock.Of<IForumBehaviorSignalService>());
        ctrl.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
        return ctrl;
    }

    private async Task SeedInventoryAsync(string userId, string skillId)
    {
        await fx.GetDatabase().GetCollection<SkillInventoryRecord>("user_skill_inventory")
            .InsertOneAsync(new SkillInventoryRecord { UserId = userId, SkillId = skillId, Consumed = false });
    }

    [Fact]
    public async Task Scan_spends_one_real_accounting_item_and_no_other_copy()
    {
        await fx.ClearAsync();
        var inventory = fx.GetDatabase().GetCollection<BsonDocument>("user_skill_inventory");
        foreach (var user in new[] { "u1", "u1", "u2" })
        {
            // 账务服务使用 BSON ObjectId，区别于部分历史测试数据的字符串主键。
            await inventory.InsertOneAsync(new BsonDocument
            {
                { "_id", ObjectId.GenerateNewId() }, { "UserId", user }, { "SkillId", "behavior_scan" },
                { "GrantedAtUtc", DateTime.UtcNow }, { "Consumed", false },
            });
        }
        var ctrl = Controller(Principal("u1"));
        Assert.IsType<OkObjectResult>(await ctrl.BehaviorScan("other"));
        Assert.Equal(1, await inventory.CountDocumentsAsync(new BsonDocument { { "UserId", "u1" }, { "Consumed", false } }));
        Assert.Equal(1, await inventory.CountDocumentsAsync(new BsonDocument { { "UserId", "u2" }, { "Consumed", false } }));
        Assert.IsType<OkObjectResult>(await ctrl.BehaviorScan("other"));
        Assert.Equal(403, Assert.IsType<ObjectResult>(await ctrl.BehaviorScan("other")).StatusCode);
    }

    [Theory]
    [InlineData("behavior_scan")]
    [InlineData("public_inquiry")]
    public async Task One_copy_cannot_fulfill_multiple_concurrent_requests(string skillId)
    {
        await fx.ClearAsync();
        await SeedInventoryAsync("same", skillId);
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
        {
            var ctrl = Controller(Principal("same"));
            return skillId == "behavior_scan" ? ctrl.BehaviorScan("target") :
                ctrl.PublicInquiry(new PublicInquiryRequest { TargetUserId = "target", Question = $"提问 {i}" });
        }));
        Assert.Single(responses.OfType<OkObjectResult>());
        Assert.Equal(7, responses.OfType<ObjectResult>().Count(r => r.StatusCode == 403));
        var expected = skillId == "behavior_scan" ? 0 : 1;
        foreach (var collection in new[] { "forum_posts", "arena_inquiry_tasks" })
            Assert.Equal(expected, await fx.GetDatabase().GetCollection<BsonDocument>(collection)
                .CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [Fact]
    public async Task Invalid_target_or_empty_question_does_not_use_inventory()
    {
        await fx.ClearAsync();
        await SeedInventoryAsync("self", "behavior_scan");
        await SeedInventoryAsync("self", "public_inquiry");
        var ctrl = Controller(Principal("self"));
        Assert.IsType<BadRequestObjectResult>(await ctrl.BehaviorScan(" self "));
        Assert.IsType<BadRequestObjectResult>(await ctrl.PublicInquiry(new() { TargetUserId = " self ", Question = "?" }));
        Assert.IsType<BadRequestObjectResult>(await ctrl.PublicInquiry(new() { TargetUserId = "other", Question = " " }));
        Assert.True(await fx.CreateService().HasUnconsumedSkillAsync("self", "behavior_scan"));
        Assert.True(await fx.CreateService().HasUnconsumedSkillAsync("self", "public_inquiry"));
    }

    [Fact]
    public async Task BehaviorScan_unowned_returns_403()
    {
        await fx.ClearAsync();
        var r = await Controller(Principal("u1")).BehaviorScan("target");
        var obj = Assert.IsType<ObjectResult>(r);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
    }

    [Fact]
    public async Task BehaviorScan_owned_returns_word_cloud()
    {
        await fx.ClearAsync();
        await SeedInventoryAsync("u1", DetectiveSkillCatalog.BehaviorScan);
        var posts = fx.GetDatabase().GetCollection<ForumPostRecord>(JIssWeb.Model.Api.Mongo.ForumMongoSetup.PostsCollectionName);
        await posts.InsertOneAsync(new ForumPostRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Title = "hello hello",
            Body = "",
            AuthorSubId = "target",
            State = "published",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
        });

        var r = await Controller(Principal("u1")).BehaviorScan("target");
        var ok = Assert.IsType<OkObjectResult>(r);
        var body = Assert.IsType<ApiResult<List<WordCloudItem>>>(ok.Value);
        Assert.True(body.Success);
        Assert.Contains(body.Data!, x => x.Word == "hello" && x.Count == 2);
    }

    [Fact]
    public async Task BehaviorScan_rejects_self_target_with_bad_request()
    {
        await fx.ClearAsync();
        await SeedInventoryAsync("u1", DetectiveSkillCatalog.BehaviorScan);
        var r = await Controller(Principal("u1")).BehaviorScan("u1");
        Assert.IsType<BadRequestObjectResult>(r);
    }

    [Fact]
    public async Task PublicInquiry_unowned_returns_403()
    {
        await fx.ClearAsync();
        var r = await Controller(Principal("u1")).PublicInquiry(new PublicInquiryRequest { TargetUserId = "target", Question = "?" });
        var obj = Assert.IsType<ObjectResult>(r);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
    }

    [Fact]
    public async Task PublicInquiry_owned_creates_post_and_returns_id()
    {
        await fx.ClearAsync();
        await SeedInventoryAsync("u1", DetectiveSkillCatalog.PublicInquiry);
        var r = await Controller(Principal("u1")).PublicInquiry(new PublicInquiryRequest { TargetUserId = "target", Question = "你是人类吗？" });
        var ok = Assert.IsType<OkObjectResult>(r);
        var body = Assert.IsType<ApiResult<PublicInquiryResponse>>(ok.Value);
        Assert.True(body.Success);
        Assert.False(string.IsNullOrEmpty(body.Data!.PostId));

        var posts = fx.GetDatabase().GetCollection<ForumPostRecord>(JIssWeb.Model.Api.Mongo.ForumMongoSetup.PostsCollectionName);
        var post = await posts.Find(Builders<ForumPostRecord>.Filter.Eq(x => x.Id, body.Data.PostId)).FirstOrDefaultAsync();
        Assert.NotNull(post);
        Assert.Equal("你是人类吗？", post!.Body);
    }
}

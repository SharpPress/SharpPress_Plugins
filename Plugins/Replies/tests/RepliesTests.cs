using Xunit;

namespace Replies.Tests
{
    public class CommentRulesTests
    {
        [Fact]
        public void ValidCommentHasNoProblems()
        {
            Assert.Empty(CommentRules.Validate("Ana", string.Empty, "Thanks for the post."));
        }

        [Fact]
        public void EmailIsOptionalButMustBeValidWhenGiven()
        {
            Assert.Empty(CommentRules.Validate("Ana", string.Empty, "Thanks for the post."));
            Assert.Contains("replies.error.email", CommentRules.Validate("Ana", "not-an-email", "Thanks for the post."));
        }

        [Fact]
        public void BodiesAreTrimmedBeforeTheLengthCheck()
        {
            Assert.Contains("replies.error.bodyShort", CommentRules.Validate("Ana", string.Empty, "   a   "));
        }

        [Fact]
        public void LongBodyIsRejected()
        {
            var body = new string('x', CommentRules.MaxBodyLength + 1);
            Assert.Contains("replies.error.bodyLong", CommentRules.Validate("Ana", string.Empty, body));
        }

        [Fact]
        public void NewCommentsWaitWhenApprovalIsOn()
        {
            Assert.Equal(CommentStatus.Pending, CommentRules.InitialStatus(holdForApproval: true));
            Assert.Equal(CommentStatus.Approved, CommentRules.InitialStatus(holdForApproval: false));
        }

        [Fact]
        public void ThreadKeepsReplyOrderAndDepth()
        {
            var t0 = new DateTime(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc);
            var comments = new[]
            {
                new Comment { Id = 1, ParentId = 0, CreatedAt = t0, Body = "root one" },
                new Comment { Id = 2, ParentId = 0, CreatedAt = t0.AddMinutes(1), Body = "root two" },
                new Comment { Id = 3, ParentId = 1, CreatedAt = t0.AddMinutes(2), Body = "reply to one" },
                new Comment { Id = 4, ParentId = 3, CreatedAt = t0.AddMinutes(3), Body = "reply to reply" }
            };

            var thread = CommentRules.BuildThread(comments);

            Assert.Equal(new[] { 1, 3, 4, 2 }, thread.Select(item => item.Comment.Id));
            Assert.Equal(new[] { 0, 1, 2, 0 }, thread.Select(item => item.Depth));
        }

        [Fact]
        public void DeepRepliesStayAtTheLastAllowedDepth()
        {
            var t0 = new DateTime(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc);
            var comments = new[]
            {
                new Comment { Id = 1, ParentId = 0, CreatedAt = t0 },
                new Comment { Id = 2, ParentId = 1, CreatedAt = t0.AddMinutes(1) },
                new Comment { Id = 3, ParentId = 2, CreatedAt = t0.AddMinutes(2) },
                new Comment { Id = 4, ParentId = 3, CreatedAt = t0.AddMinutes(3) }
            };

            var depths = CommentRules.BuildThread(comments).Select(item => item.Depth).ToList();

            Assert.Equal(new[] { 0, 1, 2, 2 }, depths);
        }

        [Fact]
        public void OrphanRepliesAreNotShown()
        {
            var comments = new[] { new Comment { Id = 5, ParentId = 99, CreatedAt = DateTime.UtcNow } };

            Assert.Empty(CommentRules.BuildThread(comments));
        }

        [Fact]
        public void RateLimiterStopsAfterTheLimitInAnHour()
        {
            var now = new DateTime(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc);
            var limiter = new RateLimiter(() => now);

            Assert.True(limiter.TryHit("ip", 2));
            Assert.True(limiter.TryHit("ip", 2));
            Assert.False(limiter.TryHit("ip", 2));

            now = now.AddMinutes(61);
            Assert.True(limiter.TryHit("ip", 2));
        }
    }

    public class CommentServiceTests
    {
        private static readonly DateTime Now = new(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc);

        [Fact]
        public async Task OnlyApprovedCommentsAreReturnedForAPost()
        {
            var db = new MemoryDatabase();
            var service = new CommentService(db);
            await service.SubmitAsync(1, 0, "Ana", string.Empty, string.Empty, "Visible one", CommentStatus.Approved, Now);
            await service.SubmitAsync(1, 0, "Ben", string.Empty, string.Empty, "Waiting one", CommentStatus.Pending, Now);
            await service.SubmitAsync(2, 0, "Cy", string.Empty, string.Empty, "Other post", CommentStatus.Approved, Now);

            var approved = await service.ApprovedForPostAsync(1);

            Assert.Single(approved);
            Assert.Equal("Visible one", approved[0].Body);
        }

        [Fact]
        public async Task StatusCanBeChangedAndThenTheCommentAppears()
        {
            var db = new MemoryDatabase();
            var service = new CommentService(db);
            var comment = await service.SubmitAsync(1, 0, "Ana", string.Empty, string.Empty, "Waiting one", CommentStatus.Pending, Now);

            Assert.True(await service.SetStatusAsync(comment.Id, CommentStatus.Approved));

            Assert.Single(await service.ApprovedForPostAsync(1));
            Assert.False(await service.SetStatusAsync(999, CommentStatus.Spam));
        }

        [Fact]
        public async Task DeletingACommentAlsoDeletesItsReplies()
        {
            var db = new MemoryDatabase();
            var service = new CommentService(db);
            var root = await service.SubmitAsync(1, 0, "Ana", string.Empty, string.Empty, "Root", CommentStatus.Approved, Now);
            await service.SubmitAsync(1, root.Id, "Ben", string.Empty, string.Empty, "Reply", CommentStatus.Approved, Now);
            await service.SubmitAsync(1, 0, "Cy", string.Empty, string.Empty, "Another root", CommentStatus.Approved, Now);

            Assert.True(await service.DeleteAsync(root.Id));

            Assert.Equal(1, await db.CountAsync<Comment>());
            Assert.False(await service.DeleteAsync(root.Id));
        }
    }
}

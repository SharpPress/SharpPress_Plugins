using System.Text.Json;
using DigiShop.Tests;
using Xunit;

namespace Forum.Tests
{
    public class ForumImporterTests
    {
        private const string Content = """
            {"boards":[
              {"name":"News","slug":"news","staffTopics":true,"topics":[{"title":"Welcome","body":"Read this first.","pinned":true},{"title":"Second","body":"Hello"},{"title":"No text"}]},
              {"name":"Team","slug":"team","reading":"staff"},
              {"name":"Bad","slug":"search"}]}
            """;

        private readonly List<ForumNotice> _notices = new();
        private readonly ForumService _forum;

        public ForumImporterTests()
            => _forum = new ForumService(new MemoryDatabase(), () => new ForumSettings(), notice => { _notices.Add(notice); return Task.CompletedTask; }, () => DateTime.UtcNow);

        private async Task<IReadOnlyList<string>> Import(string json)
        {
            using var document = JsonDocument.Parse(json);
            return await _forum.ImportAsync(document.RootElement, "admin");
        }

        [Fact]
        public async Task BoardsAndTopicsAreAddedOnceWithoutAlerts()
        {
            Assert.Equal(2, (await Import(Content)).Count);
            Assert.Single(await Import(Content));

            var board = Assert.Single(await _forum.BoardsAsync(null));
            Assert.Equal(("news", true, 2, 2), (board.Slug, board.StaffTopics, board.Topics, board.Posts));
            var topics = await _forum.TopicsAsync(board, null);
            Assert.Equal(new[] { ("Welcome", "admin", true), ("Second", "admin", false) }, topics.Select(topic => (topic.Title, topic.Author, topic.Pinned)));
            Assert.Equal("Read this first.", Assert.Single((await _forum.PageAsync(topics[0], null, 1)).Posts).Post.Body);
            Assert.Equal(topics[0].Id, board.LastTopicId);
            Assert.Empty(_notices);
        }

        [Fact]
        public async Task ContentOfAnotherShapeIsRefused() => Assert.Single(await Import("[]"));
    }
}

using System.Text.Json;

namespace Forum
{
    public sealed partial class ForumService
    {
        public async Task<IReadOnlyList<string>> ImportAsync(JsonElement data, string username)
        {
            if (data.ValueKind != JsonValueKind.Object)
                return new[] { "The starter content must be an object." };

            var problems = new List<string>();
            var order = (await _db.GetAllAsync<ForumBoard>()).Count;
            var minutes = 0;
            foreach (var item in Items(data, "boards"))
            {
                var board = new ForumBoard
                {
                    Name = Text(item, "name", 120),
                    Slug = Text(item, "slug", 120),
                    Description = Text(item, "description", 300),
                    Section = Text(item, "section", 120),
                    StaffTopics = item.TryGetProperty("staffTopics", out var staff) && staff.ValueKind == JsonValueKind.True,
                    Reading = Text(item, "reading", 20) switch { "signedIn" => BoardAccess.SignedIn, "staff" => BoardAccess.Staff, _ => BoardAccess.Everyone },
                    SortOrder = order
                };
                var problem = await SaveBoardAsync(board);
                if (problem == "slugTaken")
                    continue;
                if (problem != null)
                {
                    problems.Add($"The board \"{board.Name}\" could not be added: {problem}.");
                    continue;
                }

                order++;
                await LockedAsync(async () =>
                {
                    foreach (var entry in Items(item, "topics"))
                    {
                        var title = CleanTitle(Text(entry, "title", MaxTitle));
                        var body = CleanBody(Text(entry, "body", MaxBody));
                        if (title.Length == 0 || body.Length == 0)
                        {
                            problems.Add($"A topic in \"{board.Name}\" has no title or text.");
                            continue;
                        }

                        var written = _clock().AddMinutes(-minutes++);
                        var topic = new ForumTopic { BoardId = board.Id, Title = title, Author = username, LastAuthor = username, Pinned = entry.TryGetProperty("pinned", out var pinned) && pinned.ValueKind == JsonValueKind.True, CreatedAt = written, LastPostAt = written };
                        await _db.SaveAsync(topic);
                        await _db.SaveAsync(new ForumPost { TopicId = topic.Id, Author = username, Body = body, IsFirst = true, CreatedAt = written });
                    }

                    await CountBoardAsync(board.Id);
                    return true;
                });
            }

            return problems;
        }

        private static IEnumerable<JsonElement> Items(JsonElement data, string name)
            => data.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).ToList() : new List<JsonElement>();

        private static string Text(JsonElement item, string name, int max)
        {
            var text = item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : string.Empty;
            return text.Length > max ? text[..max] : text;
        }
    }
}

using SharpPress.Models;
using SharpPress.Plugins;

namespace Forum
{
    public sealed record ForumNotice(string Kind, ForumTopic Topic, ForumPost Post, string Reason = "");

    public sealed record Posted(ForumTopic? Topic, ForumPost? Post, string? Problem)
    {
        public static Posted Refused(string problem) => new(null, null, problem);
    }

    public sealed record PostView(ForumPost Post, int Number);

    public sealed record TopicPage(IReadOnlyList<PostView> Posts, int Page, int Pages);

    public sealed partial class ForumService
    {
        public const int MaxTitle = 160;
        public const int MaxBody = 20000;

        private readonly IPluginDatabase _db;
        private readonly Func<ForumSettings> _settings;
        private readonly Func<ForumNotice, Task> _notify;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public ForumService(IPluginDatabase db, Func<ForumSettings> settings, Func<ForumNotice, Task> notify, Func<DateTime> clock)
        {
            _db = db;
            _settings = settings;
            _notify = notify;
            _clock = clock;
        }

        public static bool IsStaff(User? user) => user != null && user.HasRole(UserRole.Moderator);

        public static bool CanRead(ForumBoard board, User? user) => board.Reading switch
        {
            BoardAccess.Everyone => true,
            BoardAccess.SignedIn => user != null,
            _ => IsStaff(user)
        };

        public static bool CanStart(ForumBoard board, User? user) => user != null && CanRead(board, user) && (!board.StaffTopics || IsStaff(user));

        private static bool Same(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);

        private async Task<T> LockedAsync<T>(Func<Task<T>> work)
        {
            await _gate.WaitAsync();
            try
            {
                return await work();
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<IReadOnlyList<ForumBoard>> BoardsAsync(User? user)
            => (await _db.GetAllAsync<ForumBoard>()).Where(board => CanRead(board, user)).OrderBy(board => board.SortOrder).ThenBy(board => board.Id).ToList();

        public async Task<ForumBoard?> BoardAsync(string slug, User? user)
            => await _db.FindAsync<ForumBoard>(board => board.Slug == slug) is { } board && CanRead(board, user) ? board : null;

        public async Task<IReadOnlyList<ForumTopic>> TopicsAsync(ForumBoard board, User? user)
            => (await _db.WhereAsync<ForumTopic>(topic => topic.BoardId == board.Id)).Where(topic => Sees(topic, user))
                .OrderByDescending(topic => topic.Pinned).ThenByDescending(topic => topic.LastPostAt).ThenByDescending(topic => topic.Id).ToList();

        public async Task<IReadOnlyList<(ForumTopic Topic, ForumBoard Board)>> LatestAsync(int limit)
        {
            var boards = (await BoardsAsync(null)).ToDictionary(board => board.Id);
            if (boards.Count == 0)
                return Array.Empty<(ForumTopic, ForumBoard)>();
            List<(ForumTopic, ForumBoard)> Pick(IEnumerable<ForumTopic> topics)
                => topics.Where(topic => !topic.Waiting && boards.ContainsKey(topic.BoardId)).OrderByDescending(topic => topic.LastPostAt).ThenByDescending(topic => topic.Id).Take(limit).Select(topic => (topic, boards[topic.BoardId])).ToList();
            var since = _clock().AddDays(-30);
            var found = Pick(await _db.WhereAsync<ForumTopic>(topic => topic.LastPostAt >= since));
            return found.Count >= limit ? found : Pick(await _db.GetAllAsync<ForumTopic>());
        }

        private static bool Sees(ForumTopic topic, User? user) => !topic.Waiting || IsStaff(user) || (user != null && Same(topic.Author, user.Username));

        private static bool Sees(ForumPost post, User? user) => !post.Waiting || IsStaff(user) || (user != null && Same(post.Author, user.Username));

        public async Task<(ForumTopic Topic, ForumBoard Board)?> TopicAsync(int id, User? user)
        {
            if (await _db.GetAsync<ForumTopic>(id) is not { } topic || !Sees(topic, user))
                return null;
            return await _db.GetAsync<ForumBoard>(topic.BoardId) is { } board && CanRead(board, user) ? (topic, board) : null;
        }

        public async Task<ForumTopic?> LastTopicAsync(ForumBoard board) => board.LastTopicId > 0 ? await _db.GetAsync<ForumTopic>(board.LastTopicId) : null;

        private async Task<List<ForumPost>> PostsAsync(int topicId) => (await _db.WhereAsync<ForumPost>(post => post.TopicId == topicId)).OrderBy(post => post.Id).ToList();

        private int PerPage => Math.Clamp(_settings().PerPage, 5, 100);

        public static int PagesFor(int count, int perPage) => Math.Max(1, (count + perPage - 1) / perPage);

        public async Task<TopicPage> PageAsync(ForumTopic topic, User? user, int page, int postId = 0)
        {
            var visible = (await PostsAsync(topic.Id)).Where(post => Sees(post, user)).Select((post, index) => new PostView(post, index + 1)).ToList();
            var pages = PagesFor(visible.Count, PerPage);
            if (postId > 0 && visible.FirstOrDefault(view => view.Post.Id == postId) is { } wanted)
                page = (wanted.Number - 1) / PerPage + 1;
            page = Math.Clamp(page, 1, pages);
            return new TopicPage(visible.Skip((page - 1) * PerPage).Take(PerPage).ToList(), page, pages);
        }

        public async Task<ForumMute?> MuteOfAsync(string username)
        {
            var now = _clock();
            return (await _db.WhereAsync<ForumMute>(mute => mute.Username == username)).FirstOrDefault(mute => mute.Until == null || mute.Until > now);
        }

        public static string? BodyProblem(string body) => body.Length == 0 ? "empty" : body.Length > MaxBody ? "long" : null;

        public static string CleanTitle(string title) => string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        private static string CleanBody(string body) => body.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

        private async Task<(string? Problem, bool Waits)> MayPostAsync(User user)
        {
            if (await MuteOfAsync(user.Username) != null)
                return ("muted", false);
            if (IsStaff(user))
                return (null, false);
            var name = user.Username;
            var own = await _db.WhereAsync<ForumPost>(post => post.Author == name);
            var settings = _settings();
            if (settings.SecondsBetweenPosts > 0 && own.Any(post => post.CreatedAt > _clock().AddSeconds(-settings.SecondsBetweenPosts)))
                return ("tooFast", false);
            var waits = settings.ApproveFirst > 0 && own.Count(post => !post.Waiting) < settings.ApproveFirst;
            return waits && own.Count(post => post.Waiting) >= 5 ? ("waiting", false) : (null, waits);
        }

        public async Task<Posted> StartAsync(int boardId, User user, string title, string body)
        {
            title = CleanTitle(title);
            body = CleanBody(body);
            if (title.Length is 0 or > MaxTitle)
                return Posted.Refused("title");
            if (BodyProblem(body) is { } problem)
                return Posted.Refused(problem);

            var result = await LockedAsync(async () =>
            {
                if (await _db.GetAsync<ForumBoard>(boardId) is not { } board || !CanStart(board, user))
                    return Posted.Refused("missing");
                var (refused, waits) = await MayPostAsync(user);
                if (refused != null)
                    return Posted.Refused(refused);
                var now = _clock();
                var topic = new ForumTopic { BoardId = boardId, Title = title, Author = user.Username, LastAuthor = user.Username, Waiting = waits, CreatedAt = now, LastPostAt = now };
                await _db.SaveAsync(topic);
                var post = new ForumPost { TopicId = topic.Id, Author = user.Username, Body = body, IsFirst = true, Waiting = waits, CreatedAt = now };
                await _db.SaveAsync(post);
                await WatchCoreAsync(topic.Id, user.Username, true);
                await CountBoardAsync(boardId);
                return new Posted(topic, post, null);
            });
            if (result.Post != null)
                await _notify(new ForumNotice(result.Post.Waiting ? "waiting" : "topic", result.Topic!, result.Post));
            return result;
        }

        public async Task<Posted> ReplyAsync(int topicId, User user, string body)
        {
            body = CleanBody(body);
            if (BodyProblem(body) is { } problem)
                return Posted.Refused(problem);
            var result = await LockedAsync(async () =>
            {
                if (await TopicAsync(topicId, user) is not { } found)
                    return Posted.Refused("missing");
                if ((found.Topic.Locked || found.Topic.Waiting) && !IsStaff(user))
                    return Posted.Refused("locked");
                var (refused, waits) = await MayPostAsync(user);
                if (refused != null)
                    return Posted.Refused(refused);
                var post = new ForumPost { TopicId = topicId, Author = user.Username, Body = body, Waiting = waits, CreatedAt = _clock() };
                await _db.SaveAsync(post);
                await WatchCoreAsync(topicId, user.Username, true);
                if (!waits)
                    await CountTopicAsync(found.Topic);
                return new Posted(found.Topic, post, null);
            });
            if (result.Post != null)
                await _notify(new ForumNotice(result.Post.Waiting ? "waiting" : "reply", result.Topic!, result.Post));
            return result;
        }

        private async Task CountTopicAsync(ForumTopic topic)
        {
            var posts = (await PostsAsync(topic.Id)).Where(post => !post.Waiting).ToList();
            topic.Replies = posts.Count(post => !post.IsFirst);
            if (posts.LastOrDefault() is { } last)
            {
                topic.LastAuthor = last.Author;
                topic.LastPostAt = last.CreatedAt;
            }

            await _db.SaveAsync(topic);
            await CountBoardAsync(topic.BoardId);
        }

        private async Task CountBoardAsync(int boardId)
        {
            if (await _db.GetAsync<ForumBoard>(boardId) is not { } board)
                return;
            var topics = (await _db.WhereAsync<ForumTopic>(topic => topic.BoardId == boardId)).Where(topic => !topic.Waiting).ToList();
            board.Topics = topics.Count;
            board.Posts = topics.Count + topics.Sum(topic => topic.Replies);
            board.LastTopicId = topics.OrderByDescending(topic => topic.LastPostAt).ThenByDescending(topic => topic.Id).FirstOrDefault()?.Id ?? 0;
            await _db.SaveAsync(board);
        }

        public bool CanEdit(ForumPost post, ForumTopic topic, User? user)
        {
            if (user == null)
                return false;
            if (IsStaff(user))
                return true;
            var minutes = _settings().EditMinutes;
            return Same(post.Author, user.Username) && !topic.Locked && (minutes == 0 || post.CreatedAt > _clock().AddMinutes(-minutes));
        }

        public async Task<(ForumPost Post, ForumTopic Topic, ForumBoard Board)?> PostAsync(int id, User? user)
        {
            if (await _db.GetAsync<ForumPost>(id) is not { } post || !Sees(post, user) || await TopicAsync(post.TopicId, user) is not { } found)
                return null;
            return (post, found.Topic, found.Board);
        }

        public async Task<string?> EditAsync(int postId, User user, string title, string body)
        {
            title = CleanTitle(title);
            body = CleanBody(body);
            if (BodyProblem(body) is { } problem)
                return problem;
            return await LockedAsync(async () =>
            {
                if (await PostAsync(postId, user) is not { } found || !CanEdit(found.Post, found.Topic, user))
                    return "missing";
                if (await MuteOfAsync(user.Username) != null)
                    return "muted";
                if (found.Post.IsFirst && title.Length is 0 or > MaxTitle)
                    return "title";
                found.Post.Body = body;
                found.Post.EditedBy = user.Username;
                found.Post.EditedAt = _clock();
                await _db.SaveAsync(found.Post);
                if (found.Post.IsFirst && found.Topic.Title != title)
                {
                    found.Topic.Title = title;
                    await _db.SaveAsync(found.Topic);
                }

                return null;
            });
        }

        public async Task<string?> ReportAsync(int postId, User user, string reason)
        {
            reason = CleanTitle(reason);
            if (reason.Length > 300)
                reason = reason[..300];
            ForumNotice? notice = null;
            var problem = await LockedAsync<string?>(async () =>
            {
                if (await PostAsync(postId, user) is not { } found || Same(found.Post.Author, user.Username))
                    return "missing";
                var reports = await _db.WhereAsync<ForumReport>(report => report.Reporter == user.Username);
                if (reports.Any(report => report.PostId == postId))
                    return null;
                if (reports.Count(report => report.CreatedAt > _clock().AddHours(-1)) >= 10)
                    return "tooFast";
                await _db.SaveAsync(new ForumReport { PostId = postId, Reporter = user.Username, Reason = reason, CreatedAt = _clock() });
                notice = new ForumNotice("report", found.Topic, found.Post, reason);
                return null;
            });
            if (notice != null)
                await _notify(notice);
            return problem;
        }

        public async Task<IReadOnlyList<(ForumPost Post, ForumTopic Topic)>> WaitingAsync() => await WithTopicsAsync(await _db.WhereAsync<ForumPost>(post => post.Waiting));

        public async Task<IReadOnlyList<(ForumPost Post, ForumTopic Topic, IReadOnlyList<ForumReport> Reports)>> ReportsAsync()
        {
            var reports = (await _db.GetAllAsync<ForumReport>()).ToLookup(report => report.PostId);
            var posts = new List<ForumPost>();
            foreach (var group in reports.Take(200))
            {
                if (await _db.GetAsync<ForumPost>(group.Key) is { } post)
                    posts.Add(post);
            }

            return (await WithTopicsAsync(posts)).Select(pair => (pair.Post, pair.Topic, (IReadOnlyList<ForumReport>)reports[pair.Post.Id].ToList())).ToList();
        }

        private async Task<IReadOnlyList<(ForumPost Post, ForumTopic Topic)>> WithTopicsAsync(IEnumerable<ForumPost> posts)
        {
            var found = new List<(ForumPost, ForumTopic)>();
            foreach (var post in posts.OrderBy(post => post.Id).Take(200))
            {
                if (await _db.GetAsync<ForumTopic>(post.TopicId) is { } topic)
                    found.Add((post, topic));
            }

            return found;
        }

        public async Task<int> OpenWorkAsync()
            => (await _db.WhereAsync<ForumPost>(post => post.Waiting)).Count + (await _db.GetAllAsync<ForumReport>()).Select(report => report.PostId).Distinct().Count();

        public async Task ApproveAsync(int postId)
        {
            var notice = await LockedAsync(async () =>
            {
                if (await _db.GetAsync<ForumPost>(postId) is not { Waiting: true } post || await _db.GetAsync<ForumTopic>(post.TopicId) is not { } topic)
                    return null;
                post.Waiting = false;
                await _db.SaveAsync(post);
                if (post.IsFirst)
                    topic.Waiting = false;
                await CountTopicAsync(topic);
                return new ForumNotice(post.IsFirst ? "approved" : "reply", topic, post);
            });
            if (notice != null)
                await _notify(notice);
        }

        public Task DismissAsync(int postId) => LockedAsync(async () =>
        {
            foreach (var report in await _db.WhereAsync<ForumReport>(report => report.PostId == postId))
                await _db.DeleteAsync<ForumReport>(report.Id);
            return true;
        });

        public Task<bool> DeletePostAsync(int postId) => LockedAsync(async () =>
        {
            if (await _db.GetAsync<ForumPost>(postId) is not { } post)
                return false;
            if (post.IsFirst)
            {
                await DeleteTopicCoreAsync(post.TopicId);
                return true;
            }

            await DeletePostCoreAsync(post);
            if (await _db.GetAsync<ForumTopic>(post.TopicId) is { } topic)
                await CountTopicAsync(topic);
            return true;
        });

        private async Task DeletePostCoreAsync(ForumPost post)
        {
            foreach (var report in await _db.WhereAsync<ForumReport>(report => report.PostId == post.Id))
                await _db.DeleteAsync<ForumReport>(report.Id);
            await _db.DeleteAsync<ForumPost>(post.Id);
        }

        private async Task DeleteTopicCoreAsync(int topicId)
        {
            var boardId = (await _db.GetAsync<ForumTopic>(topicId))?.BoardId ?? 0;
            foreach (var post in await PostsAsync(topicId))
                await DeletePostCoreAsync(post);
            foreach (var watch in await _db.WhereAsync<ForumWatch>(watch => watch.TopicId == topicId))
                await _db.DeleteAsync<ForumWatch>(watch.Id);
            await _db.DeleteAsync<ForumTopic>(topicId);
            await CountBoardAsync(boardId);
        }

        public Task<bool> ChangeTopicAsync(int topicId, Action<ForumTopic> change) => LockedAsync(async () =>
        {
            if (await _db.GetAsync<ForumTopic>(topicId) is not { } topic)
                return false;
            change(topic);
            await _db.SaveAsync(topic);
            return true;
        });

        public Task<bool> MoveAsync(int topicId, int boardId) => LockedAsync(async () =>
        {
            if (await _db.GetAsync<ForumTopic>(topicId) is not { } topic || await _db.GetAsync<ForumBoard>(boardId) == null)
                return false;
            var from = topic.BoardId;
            topic.BoardId = boardId;
            await _db.SaveAsync(topic);
            await CountBoardAsync(from);
            await CountBoardAsync(boardId);
            return true;
        });

        public Task<bool> MuteAsync(string username, int days, string reason, string by) => LockedAsync(async () =>
        {
            foreach (var old in await _db.WhereAsync<ForumMute>(mute => mute.Username == username))
                await _db.DeleteAsync<ForumMute>(old.Id);
            reason = CleanTitle(reason);
            await _db.SaveAsync(new ForumMute { Username = username, By = by, Reason = reason.Length > 300 ? reason[..300] : reason, Until = days > 0 ? _clock().AddDays(Math.Min(days, 3650)) : null });
            return true;
        });

        public Task<bool> UnmuteAsync(string username) => LockedAsync(async () =>
        {
            foreach (var mute in await _db.WhereAsync<ForumMute>(mute => mute.Username == username))
                await _db.DeleteAsync<ForumMute>(mute.Id);
            return true;
        });

        public async Task<IReadOnlyList<ForumMute>> MutesAsync()
        {
            var now = _clock();
            return (await _db.GetAllAsync<ForumMute>()).Where(mute => mute.Until == null || mute.Until > now).OrderBy(mute => mute.Username).ToList();
        }

        private async Task WatchCoreAsync(int topicId, string username, bool on)
        {
            var existing = await _db.WhereAsync<ForumWatch>(watch => watch.TopicId == topicId && watch.Username == username);
            if (on && existing.Count == 0)
                await _db.SaveAsync(new ForumWatch { TopicId = topicId, Username = username });
            if (!on)
            {
                foreach (var watch in existing)
                    await _db.DeleteAsync<ForumWatch>(watch.Id);
            }
        }

        public Task<bool> WatchAsync(int topicId, string username, bool on) => LockedAsync(async () =>
        {
            await WatchCoreAsync(topicId, username, on);
            return true;
        });

        public async Task<bool> IsWatchingAsync(int topicId, string username)
            => await _db.FindAsync<ForumWatch>(watch => watch.TopicId == topicId && watch.Username == username) != null;

        public async Task SeenAsync(int topicId, string username)
        {
            if (await _db.FindAsync<ForumWatch>(watch => watch.TopicId == topicId && watch.Username == username) is not { Told: true } watch)
                return;
            watch.Told = false;
            await _db.SaveAsync(watch);
        }

        public Task<IReadOnlyList<string>> TakeReadersAsync(int topicId, string author) => LockedAsync<IReadOnlyList<string>>(async () =>
        {
            var names = new List<string>();
            foreach (var watch in (await _db.WhereAsync<ForumWatch>(watch => watch.TopicId == topicId)).Where(watch => !watch.Told && !Same(watch.Username, author)))
            {
                watch.Told = true;
                await _db.SaveAsync(watch);
                names.Add(watch.Username);
            }

            return names;
        });

        public async Task<IReadOnlyList<(ForumTopic Topic, ForumPost? Post)>> SearchAsync(string query, User? user, int limit)
        {
            var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Fold).Where(word => word.Length > 0).Distinct().Take(8).ToList();
            if (words.Sum(word => word.Length) < 2)
                return Array.Empty<(ForumTopic, ForumPost?)>();
            var boards = (await BoardsAsync(user)).Select(board => board.Id).ToHashSet();
            var topics = (await _db.GetAllAsync<ForumTopic>()).Where(topic => !topic.Waiting && boards.Contains(topic.BoardId)).ToDictionary(topic => topic.Id);
            var found = topics.Values.Where(topic => words.All(Fold(topic.Title).Contains)).OrderByDescending(topic => topic.LastPostAt).Take(limit).Select(topic => (topic, (ForumPost?)null)).ToList();
            if (found.Count < limit)
            {
                var taken = found.Select(pair => pair.topic.Id).ToHashSet();
                foreach (var post in (await _db.GetAllAsync<ForumPost>()).Where(post => !post.Waiting && topics.ContainsKey(post.TopicId)).OrderByDescending(post => post.Id))
                {
                    if (taken.Contains(post.TopicId) || !words.All(Fold(post.Body).Contains))
                        continue;
                    taken.Add(post.TopicId);
                    found.Add((topics[post.TopicId], post));
                    if (found.Count >= limit)
                        break;
                }
            }

            return found;
        }

        public static string Fold(string text) => text.Replace('ي', 'ی').Replace('ك', 'ک').Replace('‌', ' ').ToLowerInvariant();

        public async Task<string?> SaveBoardAsync(ForumBoard board)
        {
            board.Name = CleanTitle(board.Name);
            board.Section = CleanTitle(board.Section);
            board.Description = CleanTitle(board.Description);
            board.Slug = PostText.Slug(board.Slug.Trim().Length > 0 ? board.Slug : board.Name);
            if (board.Name.Length is 0 or > 120)
                return "name";
            if (board.Slug.Length == 0 || Reserved.Contains(board.Slug))
                return "slug";
            return await LockedAsync<string?>(async () =>
            {
                if ((await _db.GetAllAsync<ForumBoard>()).Any(other => other.Id != board.Id && other.Slug == board.Slug))
                    return "slugTaken";
                await _db.SaveAsync(board);
                await CountBoardAsync(board.Id);
                return null;
            });
        }

        public static readonly string[] Reserved = { "topic", "post", "search", "moderate", "new" };

        public Task<bool> DeleteBoardAsync(int id) => LockedAsync(async () =>
        {
            if ((await _db.WhereAsync<ForumTopic>(topic => topic.BoardId == id)).Count > 0)
                return false;
            await _db.DeleteAsync<ForumBoard>(id);
            return true;
        });

        public Task ForgetAsync(string username) => LockedAsync(async () =>
        {
            foreach (var post in await _db.WhereAsync<ForumPost>(post => post.Author == username))
            {
                post.Author = string.Empty;
                await _db.SaveAsync(post);
            }

            foreach (var topic in (await _db.GetAllAsync<ForumTopic>()).Where(topic => Same(topic.Author, username) || Same(topic.LastAuthor, username)))
            {
                if (Same(topic.Author, username))
                    topic.Author = string.Empty;
                if (Same(topic.LastAuthor, username))
                    topic.LastAuthor = string.Empty;
                await _db.SaveAsync(topic);
            }

            foreach (var watch in await _db.WhereAsync<ForumWatch>(watch => watch.Username == username))
                await _db.DeleteAsync<ForumWatch>(watch.Id);
            foreach (var report in await _db.WhereAsync<ForumReport>(report => report.Reporter == username))
                await _db.DeleteAsync<ForumReport>(report.Id);
            foreach (var mute in await _db.WhereAsync<ForumMute>(mute => mute.Username == username))
                await _db.DeleteAsync<ForumMute>(mute.Id);
            return true;
        });
    }
}

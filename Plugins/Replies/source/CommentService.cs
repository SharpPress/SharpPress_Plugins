using SharpPress.Plugins;

namespace Replies
{
    public sealed class CommentService
    {
        private readonly IPluginDatabase _db;

        public CommentService(IPluginDatabase db)
        {
            _db = db;
        }

        public async Task<IReadOnlyList<Comment>> ApprovedForPostAsync(int postId)
            => (await _db.WhereAsync<Comment>(comment => comment.PostId == postId && comment.Status == CommentStatus.Approved)).ToList();

        public async Task<Comment?> FindAsync(int id) => await _db.GetAsync<Comment>(id);

        public async Task<Comment> SubmitAsync(int postId, int parentId, string name, string email, string userName, string body, CommentStatus status, DateTime now)
        {
            var comment = new Comment
            {
                PostId = postId,
                ParentId = parentId,
                AuthorName = name,
                AuthorEmail = email,
                UserName = userName,
                Body = body,
                Status = status,
                CreatedAt = now
            };
            await _db.SaveAsync(comment);
            return comment;
        }

        public async Task<bool> SetStatusAsync(int id, CommentStatus status)
        {
            var comment = await _db.GetAsync<Comment>(id);
            if (comment == null)
                return false;

            comment.Status = status;
            await _db.SaveAsync(comment);
            return true;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            if (await _db.GetAsync<Comment>(id) == null)
                return false;

            foreach (var reply in await _db.WhereAsync<Comment>(comment => comment.ParentId == id))
                await _db.DeleteAsync<Comment>(reply.Id);
            await _db.DeleteAsync<Comment>(id);
            return true;
        }
    }
}

using DigiShop.Tests;
using Microsoft.AspNetCore.Http;
using SharpPress.Models;
using Xunit;

namespace MembersOnly.Tests
{
    public class PostGuardTests
    {
        private readonly Dictionary<int, Gate> _locks = new();
        private readonly Dictionary<int, Post> _posts = new();
        private readonly List<string> _errors = new();
        private bool _fail;

        private PostGuard Guard() => new(
            () => _fail ? throw new InvalidOperationException("db") : Task.FromResult<IReadOnlyDictionary<int, Gate>>(_locks),
            id => Task.FromResult(_posts.GetValueOrDefault(id)),
            new KeyText(),
            () => new MembersOnlySettings(),
            (user, products) => Task.FromResult(user == "buyer" && products.Contains("course")),
            products => Task.FromResult<IReadOnlyList<ProductLink>>(products.Select(slug => new ProductLink { Name = "<" + slug, Url = "/shop/product/" + slug, Price = "10" }).ToList()),
            _errors.Add);

        private static HttpContext As(string name, UserRole roles = UserRole.User)
        {
            var http = new DefaultHttpContext();
            http.Items["MembersOnly.Viewer"] = new Viewer(name.Length == 0 ? null : new User { Username = name, Roles = roles });
            http.Items["OriginalPath"] = "/blog/x";
            return http;
        }

        private Post Post(int id, string content, Gate? gate = null)
        {
            _posts[id] = new Post { Id = id, Content = content, AuthorUsername = "writer" };
            if (gate != null)
                _locks[id] = gate;
            return _posts[id];
        }

        [Fact]
        public async Task ASignedInPostHidesItsTextFromVisitorsOnly()
        {
            Post(1, "secret", Gate.Members);
            var visitor = As("");
            var html = await Guard().ContentAsync(visitor, "secret");
            Assert.DoesNotContain("secret", html);
            Assert.Contains("/login?returnUrl=%2Fblog%2Fx", html);
            Assert.Equal("private, no-store", visitor.Response.Headers.CacheControl.ToString());
            Assert.Equal("secret", await Guard().ContentAsync(As("sara"), "secret"));
            Assert.DoesNotContain("secret", await Guard().ContentAsync(null, "secret"));
        }

        [Fact]
        public async Task OpenPostsAreLeftAlone()
        {
            Post(1, "secret", Gate.Members);
            var visitor = As("");
            Assert.Equal("open", await Guard().ContentAsync(visitor, "open"));
            Assert.Empty(visitor.Response.Headers.CacheControl.ToString());
        }

        [Fact]
        public async Task RolesAndProductsEachOpenThePost()
        {
            Post(1, "secret", Gate.FromMeta("false", "Support", "https://x.test/shop/product/course/?a=1"));
            foreach (var (name, role, open) in new[] { ("sara", UserRole.User, false), ("sam", UserRole.Support, true), ("buyer", UserRole.User, true), ("boss", UserRole.Admin, true), ("writer", UserRole.User, true) })
                Assert.Equal(open, await Guard().ContentAsync(As(name, role), "secret") == "secret");
            var block = await Guard().ContentAsync(As("sara"), "secret");
            Assert.Contains("/shop/product/course", block);
            Assert.Contains("&lt;course", block);
            Assert.DoesNotContain("/login", block);
        }

        [Theory]
        [InlineData("a[members]b[/members]c", "ac", "abc")]
        [InlineData("a[members]b", "a", "ab")]
        [InlineData("a[/members]c", "ac", "ac")]
        [InlineData("a[members]b[members role=\"Support\"]x[/members]d[/members]c", "ac", "abdc")]
        [InlineData("a[members role=&quot;Support&quot;]x[/members]c", "ac", "ac")]
        [InlineData("a[members role=Suport]x[/members]c", "ac", "ac")]
        [InlineData("a[members rol=\"Support\"]x[/members]c", "ac", "ac")]
        [InlineData("a[membership]b", "a[membership]b", "a[membership]b")]
        public async Task PartsAreCutOut(string html, string visitor, string member)
        {
            var post = Post(1, html);
            Assert.Equal(visitor, await Guard().PlainAsync(As(""), post));
            Assert.Equal(member, await Guard().PlainAsync(As("sara"), post));        }

        [Fact]
        public async Task TextStaysLockedWhenAccessCannotBeChecked()
        {
            _fail = true;
            Assert.DoesNotContain("secret", await Guard().ContentAsync(As("sara"), "secret"));
            Assert.Single(_errors);
        }

        [Fact]
        public void AWrongRoleLocksInsteadOfOpening()
        {
            Assert.Null(Gate.FromMeta("false", "", " "));
            Assert.Null(Gate.FromMeta(null, null, null));
            Assert.True(Gate.FromMeta("false", "Suport", "")!.Broken);
            Assert.True(Gate.FromMeta("false", "4", "")!.Broken);
            Assert.True(Gate.FromMeta("false", "Banned", "")!.Broken);
        }

        [Fact]
        public async Task ABannedUserIsAVisitor()
        {
            Post(1, "secret", Gate.Members);
            Assert.DoesNotContain("secret", await Guard().ContentAsync(As("bad", UserRole.Banned), "secret"));
        }
    }
}

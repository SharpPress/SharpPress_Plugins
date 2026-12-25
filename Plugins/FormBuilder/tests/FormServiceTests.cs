using DigiShop.Tests;
using Xunit;

namespace FormBuilder.Tests
{
    public sealed class FormServiceTests : IDisposable
    {
        private readonly FormBuilderSettings _settings = new();
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "form-tests-" + Guid.NewGuid().ToString("N"));
        private readonly FormService _forms;
        private DateTime _now = DateTime.UtcNow;

        public FormServiceTests() => _forms = new FormService(new MemoryDatabase(), () => _settings, _folder, () => _now);

        public void Dispose()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
        }

        private async Task<BuiltForm> Form(params FormField[] fields)
        {
            var form = new BuiltForm { Title = "Job " + _forms.Forms.Count };
            Assert.Null(await _forms.SaveAsync(form));
            foreach (var field in fields)
                Assert.Null(await _forms.SaveFieldAsync(form.Id, field));
            return _forms.Forms.First(item => item.Id == form.Id);
        }

        private Task<SendResult> Send(BuiltForm form, string user, Dictionary<string, string[]> values, SentFile? file = null, bool mayTry = true)
            => _forms.SendAsync(form, user, key => values.GetValueOrDefault(key) ?? Array.Empty<string>(), _ => file, () => mayTry);

        private static SentFile File(string name, int size = 3) => new(name, size, target => target.WriteAsync(new byte[size]).AsTask());

        [Fact]
        public async Task AnswersAreCheckedAndSaved()
        {
            var form = await Form(new FormField { Label = "Name", Required = true }, new FormField { Label = "Size", Type = "radio", Options = { "S", " L ", "", "S" } }, new FormField { Label = "Part", Type = "heading" });
            var bad = await Send(form, "", new() { ["2"] = new[] { "XL" } });
            Assert.Equal(new Dictionary<string, string> { ["1"] = "required", ["2"] = "choice" }, bad.Problems);
            Assert.Empty(await _forms.EntriesAsync(form.Id));

            var good = await Send(form, "sara", new() { ["1"] = new[] { " Sara " }, ["2"] = new[] { "L" } });
            Assert.Equal(new[] { ("Name", "Sara"), ("Size", "L") }, good.Entry!.AnswerList().Select(answer => (answer.Label, answer.Value)));
            Assert.Single(await _forms.UnreadAsync());
        }

        [Theory]
        [InlineData("email", "a@b.test", true)]
        [InlineData("email", "nope", false)]
        [InlineData("tel", "+98 (912) 345-67", true)]
        [InlineData("tel", "۰۹۱۲۳۴۵", true)]
        [InlineData("tel", "call me", false)]
        [InlineData("number", "-12.5", true)]
        [InlineData("number", "۱۲", true)]
        [InlineData("number", "1e5", false)]
        [InlineData("date", "2026-02-28", true)]
        [InlineData("date", "2026-02-30", false)]
        [InlineData("agree", "1", true)]
        [InlineData("agree", "0", false)]
        [InlineData("select", "B", true)]
        [InlineData("select", "C", false)]
        public void EachTypeHasItsOwnRule(string type, string value, bool fine)
            => Assert.Equal(fine, FormService.Check(new FormField { Type = type, Required = true, Options = { "A", "B" } }, new[] { value }, out _) == null);

        [Fact]
        public void PersianDigitsAreStoredAsPlainOnes()
        {
            FormService.Check(new FormField { Type = "tel" }, new[] { "۰۹۱۲۳" }, out var phone);
            FormService.Check(new FormField { Type = "number" }, new[] { "۱٫۵" }, out var number);
            Assert.Equal(("09123", "1.5"), (phone, number));
        }

        [Fact]
        public void SeveralChoicesKeepTheirOrderAndRefuseStrangers()
        {
            var field = new FormField { Type = "checkboxes", Options = { "A", "B", "C" } };
            Assert.Null(FormService.Check(field, new[] { "C", "A" }, out var value));
            Assert.Equal("A\nC", value);
            Assert.Equal("choice", FormService.Check(field, new[] { "A", "X" }, out _));
        }

        [Fact]
        public async Task FilesAreCheckedStoredAndDeletedWithTheEntry()
        {
            _settings.MaxFileMb = 1;
            var form = await Form(new FormField { Label = "CV", Type = "file", Required = true });
            Assert.Equal("required", (await Send(form, "", new())).Problems["1"]);
            Assert.Equal("fileType", (await Send(form, "", new(), File("x.exe"))).Problems["1"]);
            Assert.Equal("fileType", (await Send(form, "", new(), File("noextension"))).Problems["1"]);
            Assert.Equal("fileSize", (await Send(form, "", new(), File("x.pdf", 1024 * 1024 + 1))).Problems["1"]);
            Assert.False(Directory.Exists(_folder));

            var entry = (await Send(form, "", new(), File("..\\..\\my cv.PDF"))).Entry!;
            var answer = Assert.Single((await _forms.EntryAsync(entry.Id))!.AnswerList());
            Assert.Equal("my cv.PDF", answer.Value);
            var stored = (await _forms.FileAsync(answer.FileId))!.Value;
            Assert.Equal(_folder, Path.GetDirectoryName(stored.Path));
            Assert.Equal(string.Empty, Path.GetExtension(stored.Path));
            await _forms.DeleteEntryAsync(entry.Id);
            Assert.False(System.IO.File.Exists(stored.Path));
            Assert.Null(await _forms.FileAsync(answer.FileId));
        }

        [Fact]
        public async Task AFailedUploadLeavesNothingBehind()
        {
            var form = await Form(new FormField { Label = "CV", Type = "file" });
            await Assert.ThrowsAsync<IOException>(() => Send(form, "", new(), new SentFile("a.pdf", 5, _ => throw new IOException())));
            Assert.Empty(await _forms.EntriesAsync(form.Id));
        }

        [Fact]
        public async Task ClosedLimitedAndOneTimeFormsRefuse()
        {
            var form = await Form(new FormField { Label = "Name" });
            var values = new Dictionary<string, string[]> { ["1"] = new[] { "x" } };
            Assert.Equal("empty", (await Send(form, "", new())).Problem);
            Assert.Equal("tooOften", (await Send(form, "", values, mayTry: false)).Problem);
            form.OncePerUser = true;
            Assert.Equal("signIn", (await Send(form, "", values)).Problem);
            var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => Send(form, "sara", values))));
            Assert.Single(results, result => result.Entry != null);
            form.IsOpen = false;
            Assert.Equal("closed", (await Send(form, "ali", values)).Problem);
        }

        [Fact]
        public async Task FieldsKeepTheirKeysWhenOthersChange()
        {
            var form = await Form(new FormField { Label = "A" }, new FormField { Label = "B" }, new FormField { Label = "C" });
            await _forms.DeleteFieldAsync(form.Id, "2");
            await _forms.MoveFieldAsync(form.Id, "3", -1);
            await _forms.MoveFieldAsync(form.Id, "3", -1);
            await _forms.SaveFieldAsync(form.Id, new FormField { Label = "D" });
            await _forms.SaveFieldAsync(form.Id, new FormField { Key = "1", Label = "A2" });
            Assert.Equal(new[] { "3C", "1A2", "4D" }, _forms.Forms.First(item => item.Id == form.Id).FieldList().Select(field => field.Key + field.Label));
            Assert.Equal("options", await _forms.SaveFieldAsync(form.Id, new FormField { Label = "E", Type = "select" }));
            Assert.Equal("label", await _forms.SaveFieldAsync(form.Id, new FormField { Label = " " }));
        }

        [Fact]
        public async Task TheCsvIsSafeInASpreadsheet()
        {
            var form = await Form(new FormField { Label = "Name" }, new FormField { Label = "Note, long", Type = "textarea" }, new FormField { Label = "Old" });
            await Send(form, "sara", new() { ["1"] = new[] { "=HYPERLINK(1)" }, ["2"] = new[] { "a \"b\"\nc" }, ["3"] = new[] { "-5" } });
            await _forms.DeleteFieldAsync(form.Id, "3");
            var csv = FormService.Csv(_forms.Forms.First(item => item.Id == form.Id), await _forms.EntriesAsync(form.Id), "Date", "User", _ => "D");
            Assert.Equal("Date,User,Name,\"Note, long\",Old\r\nD,sara,'=HYPERLINK(1),\"a \"\"b\"\" | c\",-5\r\n", csv);
        }

        [Fact]
        public async Task OldEntriesAndDeletedUsersAreCleaned()
        {
            var form = await Form(new FormField { Label = "Name" });
            var values = new Dictionary<string, string[]> { ["1"] = new[] { "x" } };
            await Send(form, "sara", values);
            await Send(form, "", values);
            await _forms.ForgetAsync("sara");
            Assert.Single(await _forms.EntriesAsync(form.Id));
            _now = _now.AddDays(10);
            await Send(form, "", values);
            await _forms.CleanAsync();
            Assert.Equal(2, (await _forms.EntriesAsync(form.Id)).Count);
            form.KeepDays = 7;
            await _forms.SaveAsync(form);
            await _forms.CleanAsync();
            Assert.Single(await _forms.EntriesAsync(form.Id));
        }

        [Fact]
        public async Task FormDetailsAreChecked()
        {
            await Form();
            Assert.Equal("title", await _forms.SaveAsync(new BuiltForm()));
            Assert.Equal("slugTaken", await _forms.SaveAsync(new BuiltForm { Title = "Job 0" }));
            Assert.Equal("email", await _forms.SaveAsync(new BuiltForm { Title = "x", NotifyEmail = "nope" }));
            Assert.Equal(2, FormService.Emails("a@b.test, c@d.test; nope A@b.test").Count);
        }

        [Fact]
        public void TheHourlyLimitCountsPerAddress()
        {
            var limit = new SendLimit(() => _now);
            Assert.True(limit.TryHit("a", 1));
            Assert.False(limit.TryHit("a", 1));
            Assert.True(limit.TryHit("b", 1));
            _now = _now.AddMinutes(61);
            Assert.True(limit.TryHit("a", 1));
            Assert.True(limit.TryHit("a", 0));
        }
    }
}

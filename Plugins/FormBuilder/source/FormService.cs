using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpPress.Models;
using SharpPress.Plugins;

namespace FormBuilder
{
    public class FormBuilderSettings
    {
        [Display(Name = "formbuilder.settings.perHour", Description = "formbuilder.settings.perHourHelp")]
        [Range(0, 1000)]
        public int MaxPerHour { get; set; } = 10;

        [Display(Name = "formbuilder.settings.fileMb")]
        [Range(1, 20)]
        public int MaxFileMb { get; set; } = 5;

        [Display(Name = "formbuilder.settings.fileTypes", Description = "formbuilder.settings.fileTypesHelp")]
        [StringLength(300)]
        public string FileTypes { get; set; } = "jpg, jpeg, png, webp, gif, pdf, doc, docx, xls, xlsx, txt, zip";

        public IReadOnlyList<string> Extensions()
            => FileTypes.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(type => "." + type.Trim().TrimStart('.').ToLowerInvariant()).Where(type => type.Length > 1).Distinct().ToList();
    }

    public sealed class FormField
    {
        public string Key { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Type { get; set; } = "text";
        public bool Required { get; set; }
        public string Help { get; set; } = string.Empty;
        public List<string> Options { get; set; } = new();
    }

    public class BuiltForm : FeatherData
    {
        [StringLength(160)] public string Title { get; set; } = string.Empty;
        [StringLength(120)] public string Slug { get; set; } = string.Empty;
        public string Intro { get; set; } = string.Empty;
        public string Fields { get; set; } = "[]";
        [StringLength(80)] public string ButtonText { get; set; } = string.Empty;
        public string ThanksText { get; set; } = string.Empty;
        [StringLength(300)] public string NotifyEmail { get; set; } = string.Empty;
        public bool IsOpen { get; set; } = true;
        public bool SignedInOnly { get; set; }
        public bool OncePerUser { get; set; }
        public int KeepDays { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<FormField> FieldList()
        {
            try
            {
                return JsonSerializer.Deserialize<List<FormField>>(Fields) ?? new();
            }
            catch (JsonException)
            {
                return new();
            }
        }

        public void SetFields(IEnumerable<FormField> fields) => Fields = JsonSerializer.Serialize(fields);
    }

    public sealed class FormAnswer
    {
        public string Key { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public int FileId { get; set; }
    }

    public class BuiltFormEntry : FeatherData
    {
        public int FormId { get; set; }
        [StringLength(96)] public string Username { get; set; } = string.Empty;
        public string Answers { get; set; } = "[]";
        public bool IsRead { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<FormAnswer> AnswerList()
        {
            try
            {
                return JsonSerializer.Deserialize<List<FormAnswer>>(Answers) ?? new();
            }
            catch (JsonException)
            {
                return new();
            }
        }
    }

    public class BuiltFormFile : FeatherData
    {
        public int EntryId { get; set; }
        [StringLength(200)] public string Name { get; set; } = string.Empty;
        [StringLength(64)] public string StoredAs { get; set; } = string.Empty;
        public long Size { get; set; }
    }

    public sealed record SentFile(string Name, long Size, Func<Stream, Task> CopyAsync);

    public sealed record SendResult(BuiltFormEntry? Entry, IReadOnlyDictionary<string, string> Problems, string? Problem = null)
    {
        public static SendResult Refused(string problem) => new(null, new Dictionary<string, string>(), problem);
    }

    public sealed class FormService
    {
        public const int MaxFields = 60;
        public const int MaxOptions = 100;
        public const string InputPrefix = "f-";
        public static readonly string[] Types = { "text", "textarea", "email", "tel", "number", "date", "select", "radio", "checkboxes", "agree", "file", "heading" };
        public static readonly string[] WithOptions = { "select", "radio", "checkboxes" };

        private static readonly Regex SlugRule = new(@"[^\p{L}\p{Nd}]+", RegexOptions.CultureInvariant);

        private readonly IPluginDatabase _db;
        private readonly Func<FormBuilderSettings> _settings;
        private readonly Func<DateTime> _clock;
        private readonly string _folder;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private volatile IReadOnlyList<BuiltForm> _forms = Array.Empty<BuiltForm>();

        public FormService(IPluginDatabase db, Func<FormBuilderSettings> settings, string folder, Func<DateTime> clock)
        {
            _db = db;
            _settings = settings;
            _folder = folder;
            _clock = clock;
        }

        public IReadOnlyList<BuiltForm> Forms => _forms;

        public async Task LoadAsync() => _forms = (await _db.GetAllAsync<BuiltForm>()).OrderByDescending(form => form.Id).ToList();

        public BuiltForm? Find(string slug) => _forms.FirstOrDefault(form => form.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase));

        public static string Slug(string text)
        {
            var slug = SlugRule.Replace(text.Trim().ToLowerInvariant(), "-").Trim('-');
            return slug.Length > 100 ? slug[..100].Trim('-') : slug;
        }

        public static string Line(string? text, int max)
        {
            var clean = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return clean.Length > max ? clean[..max] : clean;
        }

        public static IReadOnlyList<string> Emails(string text)
            => text.Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(address => new EmailAddressAttribute().IsValid(address)).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();

        public async Task<string?> SaveAsync(BuiltForm form)
        {
            form.Title = Line(form.Title, 160);
            form.Slug = Slug(form.Slug.Trim().Length > 0 ? form.Slug : form.Title);
            form.ButtonText = Line(form.ButtonText, 80);
            form.KeepDays = Math.Clamp(form.KeepDays, 0, 3650);
            if (form.Title.Length == 0)
                return "title";
            if (form.Slug.Length == 0)
                return "slug";
            if (form.NotifyEmail.Trim().Length > 0 && Emails(form.NotifyEmail).Count == 0)
                return "email";
            await _gate.WaitAsync();
            try
            {
                if (_forms.Any(other => other.Id != form.Id && other.Slug == form.Slug))
                    return "slugTaken";
                await _db.SaveAsync(form);
                await LoadAsync();
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<string?> ChangeFieldsAsync(int formId, Func<List<FormField>, string?> change)
        {
            await _gate.WaitAsync();
            try
            {
                if (await _db.GetAsync<BuiltForm>(formId) is not { } form)
                    return "missing";
                var fields = form.FieldList();
                if (change(fields) is { } problem)
                    return problem;
                form.SetFields(fields);
                await _db.SaveAsync(form);
                await LoadAsync();
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }

        public Task<string?> SaveFieldAsync(int formId, FormField field) => ChangeFieldsAsync(formId, fields =>
        {
            field.Label = Line(field.Label, 300);
            field.Help = Line(field.Help, 300);
            field.Options = field.Options.Select(option => Line(option, 200)).Where(option => option.Length > 0).Distinct().Take(MaxOptions).ToList();
            if (field.Label.Length == 0)
                return "label";
            if (!Types.Contains(field.Type))
                return "missing";
            if (WithOptions.Contains(field.Type) && field.Options.Count == 0)
                return "options";
            var index = fields.FindIndex(existing => existing.Key == field.Key);
            if (index >= 0)
            {
                fields[index] = field;
                return null;
            }

            if (fields.Count >= MaxFields)
                return "tooMany";
            var number = fields.Select(existing => int.TryParse(existing.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var key) ? key : 0).DefaultIfEmpty().Max() + 1;
            field.Key = number.ToString(CultureInfo.InvariantCulture);
            fields.Add(field);
            return null;
        });

        public Task<string?> MoveFieldAsync(int formId, string key, int by) => ChangeFieldsAsync(formId, fields =>
        {
            var from = fields.FindIndex(field => field.Key == key);
            var to = from + Math.Sign(by);
            if (from >= 0 && to >= 0 && to < fields.Count)
                (fields[from], fields[to]) = (fields[to], fields[from]);
            return null;
        });

        public Task<string?> DeleteFieldAsync(int formId, string key) => ChangeFieldsAsync(formId, fields =>
        {
            fields.RemoveAll(field => field.Key == key);
            return null;
        });

        public static string Digits(string text)
        {
            var clean = new StringBuilder(text.Length);
            foreach (var c in text)
                clean.Append(char.IsDigit(c) && c > '9' ? (char)('0' + (int)char.GetNumericValue(c)) : c == '٫' ? '.' : c);
            return clean.ToString();
        }

        public static string? Check(FormField field, IReadOnlyList<string> given, out string value)
        {
            var lines = given.Select(item => item.Replace("\r\n", "\n", StringComparison.Ordinal).Trim()).Where(item => item.Length > 0).ToList();
            value = lines.FirstOrDefault() ?? string.Empty;
            if (field.Type == "heading")
                return null;
            if (field.Type == "checkboxes")
            {
                var chosen = field.Options.Where(lines.Contains).ToList();
                value = string.Join("\n", chosen);
                return lines.Any(line => !field.Options.Contains(line)) ? "choice" : chosen.Count == 0 && field.Required ? "required" : null;
            }

            if (field.Type == "agree")
            {
                value = value == "1" ? "1" : string.Empty;
                return value.Length == 0 && field.Required ? "agree" : null;
            }

            if (value.Length == 0)
                return field.Required ? "required" : null;
            switch (field.Type)
            {
                case "textarea":
                    return value.Length > 10000 ? "long" : null;
                case "email":
                    return value.Length <= 200 && new EmailAddressAttribute().IsValid(value) && !value.Any(char.IsWhiteSpace) ? null : "email";
                case "tel":
                    value = Digits(value);
                    return value.Length <= 30 && value.Count(char.IsDigit) >= 3 && value.All(c => char.IsAsciiDigit(c) || c is '+' or ' ' or '-' or '(' or ')') ? null : "tel";
                case "number":
                    value = Digits(value);
                    return value.Length <= 30 && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _) ? null : "number";
                case "date":
                    value = Digits(value);
                    return DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? null : "date";
                case "select" or "radio":
                    return field.Options.Contains(value) ? null : "choice";
                default:
                    return value.Length > 500 ? "long" : null;
            }
        }

        public string? CheckFile(FormField field, SentFile? file)
        {
            if (file == null || file.Size == 0)
                return field.Required ? "required" : null;
            var settings = _settings();
            if (file.Size > settings.MaxFileMb * 1024L * 1024L)
                return "fileSize";
            return settings.Extensions().Contains(Path.GetExtension(file.Name).ToLowerInvariant()) ? null : "fileType";
        }

        public async Task<bool> HasSentAsync(int formId, string username)
            => username.Length > 0 && await _db.FindAsync<BuiltFormEntry>(entry => entry.FormId == formId && entry.Username == username) != null;

        public async Task<SendResult> SendAsync(BuiltForm form, string username, Func<string, IReadOnlyList<string>> values, Func<string, SentFile?> files, Func<bool> mayTry)
        {
            if (!form.IsOpen)
                return SendResult.Refused("closed");
            if ((form.SignedInOnly || form.OncePerUser) && username.Length == 0)
                return SendResult.Refused("signIn");

            var problems = new Dictionary<string, string>();
            var answers = new List<FormAnswer>();
            var uploads = new List<(FormAnswer Answer, SentFile File)>();
            foreach (var field in form.FieldList().Where(field => field.Type != "heading"))
            {
                string value;
                string? problem;
                if (field.Type == "file")
                {
                    var file = files(field.Key);
                    problem = CheckFile(field, file);
                    value = file is { Size: > 0 } ? CleanName(file.Name) : string.Empty;
                    var answer = new FormAnswer { Key = field.Key, Label = field.Label, Value = value };
                    answers.Add(answer);
                    if (problem == null && file is { Size: > 0 })
                        uploads.Add((answer, file));
                }
                else
                {
                    problem = Check(field, values(field.Key), out value);
                    answers.Add(new FormAnswer { Key = field.Key, Label = field.Label, Value = value });
                }

                if (problem != null)
                    problems[field.Key] = problem;
            }

            if (problems.Count > 0)
                return new SendResult(null, problems);
            if (answers.All(answer => answer.Value.Length == 0))
                return SendResult.Refused("empty");
            if (!mayTry())
                return SendResult.Refused("tooOften");

            await _gate.WaitAsync();
            try
            {
                if (form.OncePerUser && await HasSentAsync(form.Id, username))
                    return SendResult.Refused("once");
                var entry = new BuiltFormEntry { FormId = form.Id, Username = username, Answers = JsonSerializer.Serialize(answers), CreatedAt = _clock() };
                await _db.SaveAsync(entry);
                try
                {
                    foreach (var (answer, file) in uploads)
                    {
                        var stored = new BuiltFormFile { EntryId = entry.Id, Name = answer.Value, StoredAs = Guid.NewGuid().ToString("N"), Size = file.Size };
                        Directory.CreateDirectory(_folder);
                        await using (var target = new FileStream(Path.Combine(_folder, stored.StoredAs), FileMode.CreateNew))
                            await file.CopyAsync(target);
                        await _db.SaveAsync(stored);
                        answer.FileId = stored.Id;
                    }

                    if (uploads.Count > 0)
                    {
                        entry.Answers = JsonSerializer.Serialize(answers);
                        await _db.SaveAsync(entry);
                    }
                }
                catch
                {
                    await DeleteEntryCoreAsync(entry.Id);
                    throw;
                }

                return new SendResult(entry, problems);
            }
            finally
            {
                _gate.Release();
            }
        }

        public static string CleanName(string name)
        {
            var clean = new string(Path.GetFileName(name.Replace('\\', '/')).Where(c => !char.IsControl(c) && c is not ('"' or '<' or '>' or '|' or ':' or '*' or '?')).ToArray()).Trim();
            if (clean.Length <= 150)
                return clean.Length == 0 ? "file" : clean;
            var extension = Path.GetExtension(clean);
            return clean[..(150 - extension.Length)] + extension;
        }

        public async Task<(string Path, string Name)?> FileAsync(int id)
        {
            if (await _db.GetAsync<BuiltFormFile>(id) is not { } file)
                return null;
            var path = Path.Combine(_folder, Path.GetFileName(file.StoredAs));
            return File.Exists(path) ? (path, file.Name) : null;
        }

        public async Task<IReadOnlyList<BuiltFormEntry>> EntriesAsync(int formId)
            => (await _db.WhereAsync<BuiltFormEntry>(entry => entry.FormId == formId)).OrderByDescending(entry => entry.Id).ToList();

        public async Task<BuiltFormEntry?> EntryAsync(int id) => await _db.GetAsync<BuiltFormEntry>(id);

        public async Task<IReadOnlyList<BuiltFormEntry>> UnreadAsync() => await _db.WhereAsync<BuiltFormEntry>(entry => !entry.IsRead);

        public async Task MarkAsync(BuiltFormEntry entry, bool read)
        {
            entry.IsRead = read;
            await _db.SaveAsync(entry);
        }

        private async Task DeleteEntryCoreAsync(int id)
        {
            foreach (var file in await _db.WhereAsync<BuiltFormFile>(file => file.EntryId == id))
            {
                var path = Path.Combine(_folder, Path.GetFileName(file.StoredAs));
                if (File.Exists(path))
                    File.Delete(path);
                await _db.DeleteAsync<BuiltFormFile>(file.Id);
            }

            await _db.DeleteAsync<BuiltFormEntry>(id);
        }

        public async Task DeleteEntryAsync(int id)
        {
            await _gate.WaitAsync();
            try
            {
                await DeleteEntryCoreAsync(id);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task DeleteFormAsync(int id)
        {
            await _gate.WaitAsync();
            try
            {
                foreach (var entry in await EntriesAsync(id))
                    await DeleteEntryCoreAsync(entry.Id);
                await _db.DeleteAsync<BuiltForm>(id);
                await LoadAsync();
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task ForgetAsync(string username)
        {
            foreach (var entry in await _db.WhereAsync<BuiltFormEntry>(entry => entry.Username == username))
                await DeleteEntryAsync(entry.Id);
        }

        public async Task CleanAsync()
        {
            foreach (var form in _forms.Where(form => form.KeepDays > 0))
            {
                var cutoff = _clock().AddDays(-form.KeepDays);
                foreach (var entry in await _db.WhereAsync<BuiltFormEntry>(entry => entry.FormId == form.Id && entry.CreatedAt < cutoff))
                    await DeleteEntryAsync(entry.Id);
            }
        }

        private static string Cell(string value)
        {
            if (value.Length > 0 && (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') && !decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
                value = "'" + value;
            return value.IndexOfAny(new[] { ',', '"', '\n', '\r', ';' }) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
        }

        public static string Csv(BuiltForm form, IReadOnlyList<BuiltFormEntry> entries, string dateLabel, string userLabel, Func<DateTime, string> date)
        {
            var columns = form.FieldList().Where(field => field.Type != "heading").Select(field => (field.Key, field.Label)).ToList();
            var rows = entries.Select(entry => (Entry: entry, Answers: entry.AnswerList())).ToList();
            foreach (var answer in rows.SelectMany(row => row.Answers))
            {
                if (columns.All(column => column.Key != answer.Key))
                    columns.Add((answer.Key, answer.Label));
            }

            var csv = new StringBuilder();
            csv.Append(string.Join(',', new[] { dateLabel, userLabel }.Concat(columns.Select(column => column.Label)).Select(Cell))).Append("\r\n");
            foreach (var (entry, answers) in rows)
                csv.Append(string.Join(',', new[] { date(entry.CreatedAt), entry.Username }.Concat(columns.Select(column => (answers.FirstOrDefault(answer => answer.Key == column.Key)?.Value ?? string.Empty).Replace("\n", " | ", StringComparison.Ordinal))).Select(Cell))).Append("\r\n");
            return csv.ToString();
        }
    }

    public sealed class SendLimit
    {
        private readonly Func<DateTime> _clock;
        private readonly Dictionary<string, List<DateTime>> _hits = new(StringComparer.Ordinal);

        public SendLimit(Func<DateTime> clock) => _clock = clock;

        public bool TryHit(string key, int maxPerHour)
        {
            if (maxPerHour <= 0)
                return true;
            lock (_hits)
            {
                var now = _clock();
                var cutoff = now.AddHours(-1);
                if (_hits.Count > 5000)
                {
                    foreach (var old in _hits.Where(pair => pair.Value.All(time => time < cutoff)).Select(pair => pair.Key).ToList())
                        _hits.Remove(old);
                }

                if (!_hits.TryGetValue(key, out var times))
                    _hits[key] = times = new List<DateTime>();
                times.RemoveAll(time => time < cutoff);
                if (times.Count >= maxPerHour)
                    return false;
                times.Add(now);
                return true;
            }
        }
    }
}

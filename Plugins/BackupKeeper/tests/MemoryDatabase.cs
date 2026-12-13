using System.Linq.Expressions;
using SharpPress.Models;
using SharpPress.Plugins;

namespace BackupKeeper.Tests
{
    public sealed class MemoryDatabase : IPluginDatabase
    {
        private readonly Dictionary<Type, List<FeatherData>> _tables = new();
        private int _nextId = 1;

        private List<FeatherData> Table<T>()
        {
            if (!_tables.TryGetValue(typeof(T), out var rows))
            {
                rows = new List<FeatherData>();
                _tables[typeof(T)] = rows;
            }

            return rows;
        }

        public Task CreateTableAsync<T>() where T : FeatherData, new()
        {
            Table<T>();
            return Task.CompletedTask;
        }

        public Task CreateIndexAsync<T>(string columnName, bool unique = false) where T : FeatherData, new() => Task.CompletedTask;

        public Task<List<T>> GetAllAsync<T>() where T : FeatherData, new() => Task.FromResult(Table<T>().Cast<T>().ToList());

        public Task<T?> GetAsync<T>(int id) where T : FeatherData, new() => Task.FromResult(Table<T>().Cast<T>().FirstOrDefault(row => row.Id == id));

        public Task<T?> FindAsync<T>(Expression<Func<T, bool>> predicate) where T : FeatherData, new()
            => Task.FromResult(Table<T>().Cast<T>().FirstOrDefault(predicate.Compile()));

        public Task<List<T>> WhereAsync<T>(Expression<Func<T, bool>> predicate) where T : FeatherData, new()
            => Task.FromResult(Table<T>().Cast<T>().Where(predicate.Compile()).ToList());

        public Task<long> CountAsync<T>() where T : FeatherData, new() => Task.FromResult((long)Table<T>().Count);

        public Task SaveAsync<T>(T item) where T : FeatherData, new()
        {
            if (item.Id == 0)
                item.Id = _nextId++;
            var rows = Table<T>();
            rows.RemoveAll(row => row.Id == item.Id);
            rows.Add(item);
            return Task.CompletedTask;
        }

        public Task DeleteAsync<T>(int id) where T : FeatherData, new()
        {
            Table<T>().RemoveAll(row => row.Id == id);
            return Task.CompletedTask;
        }

        public IQueryable<T> Query<T>() where T : FeatherData, new() => Table<T>().Cast<T>().AsQueryable();

        public Task MigrateAsync(int version, Func<Task> migration) => migration();
    }
}

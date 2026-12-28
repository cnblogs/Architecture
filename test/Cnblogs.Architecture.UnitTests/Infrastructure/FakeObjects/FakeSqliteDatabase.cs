using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;

/// <summary>
///     基于文件的 SQLite 测试数据库。InMemory 不支持事务，需要验证事务语义的测试使用它，
///     并通过独立连接观察“已提交”的数据。
/// </summary>
public sealed class FakeSqliteDatabase : IDisposable
{
    private readonly string _path;
    private readonly SqliteConnection _keepAliveConnection;

    /// <summary>
    ///     创建并初始化数据库。
    /// </summary>
    public FakeSqliteDatabase()
    {
        _path = Path.Combine(Path.GetTempPath(), $"cnblogs-architecture-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={_path};Pooling=False";
        _keepAliveConnection = new SqliteConnection(connectionString);
        _keepAliveConnection.Open();
        Context = new FakeDbContext(
            new DbContextOptionsBuilder<FakeDbContext>().UseSqlite(connectionString).Options);
        Context.Database.EnsureCreated();
    }

    /// <summary>
    ///     测试使用的 <see cref="FakeDbContext" />。
    /// </summary>
    public FakeDbContext Context { get; }

    /// <summary>
    ///     通过独立连接统计 <typeparamref name="TEntity" />，只有已提交的数据可见。
    /// </summary>
    /// <param name="predicate">过滤条件。</param>
    /// <typeparam name="TEntity">实体类型。</typeparam>
    /// <returns>满足条件的行数。</returns>
    public int CountCommitted<TEntity>(Expression<Func<TEntity, bool>>? predicate = null)
        where TEntity : class
    {
        using var connection = new SqliteConnection($"Data Source={_path};Pooling=False");
        connection.Open();
        using var context = new FakeDbContext(
            new DbContextOptionsBuilder<FakeDbContext>().UseSqlite(connection).Options);
        var queryable = context.Set<TEntity>().AsNoTracking();
        return predicate == null ? queryable.Count() : queryable.Count(predicate);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Context.Dispose();
        _keepAliveConnection.Dispose();
        File.Delete(_path);
    }
}

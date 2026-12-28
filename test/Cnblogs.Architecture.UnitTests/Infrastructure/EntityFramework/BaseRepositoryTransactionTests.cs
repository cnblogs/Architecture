using Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;
using Microsoft.EntityFrameworkCore;
// ReSharper disable AccessToModifiedClosure
namespace Cnblogs.Architecture.UnitTests.Infrastructure.EntityFramework;

/// <summary>
///     需要真实事务才能验证的行为。InMemory 不支持事务，这里使用 SQLite，并通过独立连接观察“已提交”的数据。
/// </summary>
public sealed class BaseRepositoryTransactionTests : IDisposable
{
    private readonly FakeSqliteDatabase _db = new();

    [Fact]
    public async Task SaveEntitiesAsync_DeferredDomainEvent_EventCarriesGeneratedIdAsync()
    {
        // Arrange
        var spy = new DomainEventMediatorSpy();
        var repository = new TestRepository(spy.Mediator, _db.Context);
        var blog = new FakeBlog();
        blog.AddDomainEvent(id => new FakeDomainEvent(id, 1));
        repository.UnitOfWork.Add(blog);

        // Act
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        var published = Assert.Single(spy.Published);
        Assert.Equal(blog.Id, ((FakeDomainEvent)published).Id);
        Assert.NotEqual(0, blog.Id);
        Assert.Equal(1, _db.CountCommitted<FakeBlog>());
    }

    [Fact]
    public async Task SaveEntitiesAsync_HandlerStagesAnotherAggregate_CommitsInOneTransactionAsync()
    {
        // Arrange
        TestArchiveRepository? archiveRepository = null;
        var committedSeenByHandlers = new List<long>();
        var spy = new DomainEventMediatorSpy(_ =>
        {
            committedSeenByHandlers.Add(_db.CountCommitted<FakeBlog>());
            archiveRepository!.UnitOfWork.Add(new FakeArchive());
            return Task.CompletedTask;
        });
        var repository = new TestRepository(spy.Mediator, _db.Context);
        archiveRepository = new TestArchiveRepository(spy.Mediator, _db.Context);
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(0, 1));
        repository.UnitOfWork.Add(blog);

        // Act
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(0, Assert.Single(committedSeenByHandlers));
        Assert.Equal(1, _db.CountCommitted<FakeBlog>());
        Assert.Equal(1, _db.CountCommitted<FakeArchive>());
    }

    [Fact]
    public async Task SaveEntitiesAsync_HandlerThrows_RollsBackAsync()
    {
        // Arrange
        TestArchiveRepository? archiveRepository = null;
        FakeArchive? stagedByHandler = null;
        var spy = new DomainEventMediatorSpy(_ =>
        {
            stagedByHandler = new FakeArchive();
            archiveRepository!.UnitOfWork.Add(stagedByHandler);
            throw new InvalidOperationException("handler fails");
        });
        var repository = new TestRepository(spy.Mediator, _db.Context);
        archiveRepository = new TestArchiveRepository(spy.Mediator, _db.Context);
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(0, 1));
        repository.UnitOfWork.Add(blog);

        // Act
        var act = () => repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        await Assert.ThrowsAsync<AggregateException>(act);
        Assert.Equal(0, _db.CountCommitted<FakeBlog>());
        Assert.Equal(0, _db.CountCommitted<FakeArchive>());
        Assert.Null(_db.Context.Database.CurrentTransaction);

        // 事务回滚后，内存中的暂存也被丢弃，之后的保存不会把它们写入。
        Assert.Equal(EntityState.Detached, _db.Context.Entry(blog).State);
        Assert.Empty(blog.DomainEvents!);
        Assert.Equal(EntityState.Detached, _db.Context.Entry(stagedByHandler!).State);
        Assert.Equal(0, await repository.UnitOfWork.SaveEntitiesAsync());
        Assert.Equal(0, _db.CountCommitted<FakeBlog>());
        Assert.Equal(0, _db.CountCommitted<FakeArchive>());
    }

    [Fact]
    public async Task SaveEntitiesAsync_HandlerCallsAddAsync_DoesNotCommitEarlyAsync()
    {
        // Arrange
        TestArchiveRepository? archiveRepository = null;
        long? committedInsideHandler = null;
        var spy = new DomainEventMediatorSpy(
            async _ =>
            {
                await archiveRepository!.AddAsync(new FakeArchive());
                committedInsideHandler = _db.CountCommitted<FakeBlog>();
            });
        var repository = new TestRepository(spy.Mediator, _db.Context);
        archiveRepository = new TestArchiveRepository(spy.Mediator, _db.Context);
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(0, 1));
        repository.UnitOfWork.Add(blog);

        // Act
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(0, committedInsideHandler);
        Assert.Equal(1, _db.CountCommitted<FakeBlog>());
        Assert.Equal(1, _db.CountCommitted<FakeArchive>());
    }

    [Fact]
    public async Task UpdateAsync_InsideCallerTransaction_DoesNotCommitAsync()
    {
        // Arrange
        var blog = new FakeBlog { Title = "original" };
        _db.Context.Add(blog);
        await _db.Context.SaveChangesAsync();
        _db.Context.ChangeTracker.Clear();
        var spy = new DomainEventMediatorSpy();
        var repository = new TestRepository(spy.Mediator, _db.Context);
        var loaded = await repository.GetAsync(blog.Id);
        loaded!.Title = "changed";
        loaded.AddDomainEvent(new FakeDomainEvent(loaded.Id, 1));
        var transaction = await _db.Context.Database.BeginTransactionAsync();

        // Act
        await repository.UpdateAsync(loaded);

        // Assert
        Assert.Same(transaction, _db.Context.Database.CurrentTransaction);
        Assert.Equal(0, _db.CountCommitted<FakeBlog>(x => x.Title == "changed"));
        Assert.Single(spy.Published);

        await transaction.CommitAsync();
        Assert.Equal(1, _db.CountCommitted<FakeBlog>(x => x.Title == "changed"));
    }

    [Fact]
    public async Task UpdateAsync_CommitsBeforeHandlersRunAsync()
    {
        // Arrange
        var blog = new FakeBlog { Title = "original" };
        _db.Context.Add(blog);
        await _db.Context.SaveChangesAsync();
        _db.Context.ChangeTracker.Clear();
        long? committedWhenHandled = null;
        var spy = new DomainEventMediatorSpy(
            _ =>
            {
                committedWhenHandled = _db.CountCommitted<FakeBlog>(x => x.Title == "changed");
                return Task.CompletedTask;
            });
        var repository = new TestRepository(spy.Mediator, _db.Context);
        var loaded = await repository.GetAsync(blog.Id);
        loaded!.Title = "changed";
        loaded.AddDomainEvent(new FakeDomainEvent(loaded.Id, 1));

        // Act
        await repository.UpdateAsync(loaded);

        // Assert
        Assert.Equal(1, committedWhenHandled);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _db.Dispose();
    }
}

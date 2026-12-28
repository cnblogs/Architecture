using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using Cnblogs.Architecture.TestShared;
using Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;
using MediatR;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
// ReSharper disable AccessToModifiedClosure
namespace Cnblogs.Architecture.UnitTests.Infrastructure.EntityFramework;

public class BaseRepositoryTests
{
    [Fact]
    public async Task GetEntityAsync_Include_GetEntityAsync()
    {
        // Arrange
        var entity = new EntityGenerator<FakeBlog>(new FakeBlog())
            .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1))
            .HasManyForEachEntity(
                x => x.Posts,
                x => x.Blog,
                new EntityGenerator<FakePost>(new FakePost())
                    .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1)))
            .GenerateSingle();
        var db = GetFakeDbContext();
        db.Add(entity);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        var got = await repository.GetAsync(entity.Id, e => e.Posts);

        // Assert
        Assert.NotNull(got);
        Assert.Equivalent(entity.Posts, got.Posts);
    }

    private static FakeDbContext GetFakeDbContext(
        string dbName = nameof(BaseRepositoryTests),
        bool ensureDeleted = true)
    {
        var options = new DbContextOptionsBuilder<FakeDbContext>().UseInMemoryDatabase(dbName)
            .Options;
        var context = new FakeDbContext(options);
        if (ensureDeleted)
        {
            context.Database.EnsureDeleted();
            context.Database.EnsureCreated();
        }

        return context;
    }

    [Fact]
    public async Task GetEntityAsync_StringBasedInclude_NotNullAsync()
    {
        // Arrange
        var entity = new EntityGenerator<FakeBlog>(new FakeBlog())
            .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1))
            .HasManyForEachEntity(
                x => x.Posts,
                x => x.Blog,
                new EntityGenerator<FakePost>(new FakePost())
                    .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1)))
            .GenerateSingle();
        var db = GetFakeDbContext();
        db.Add(entity);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        var got = await repository.GetAsync(entity.Id, new List<string>() { nameof(entity.Posts) });

        // Assert
        Assert.NotNull(got);
        Assert.Equivalent(entity.Posts, got.Posts);
    }

    [Fact]
    public async Task GetEntityAsync_ThenInclude_NotNullAsync()
    {
        // Arrange
        var entity = new EntityGenerator<FakeBlog>(new FakeBlog())
            .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1))
            .HasManyForEachEntity(
                x => x.Posts,
                x => x.Blog,
                new EntityGenerator<FakePost>(new FakePost())
                    .HasManyForEachEntity(x => x.Tags, new EntityGenerator<FakeTag>(new FakeTag()))
                    .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1)))
            .GenerateSingle();
        var db = GetFakeDbContext();
        db.Add(entity);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        var got = await repository.GetAsync(entity.Id, new List<string>() { "Posts.Tags" });

        // Assert
        Assert.NotNull(got);
        Assert.Equivalent(entity.Posts, got.Posts);
    }

    [Fact]
    public async Task GetRangeAsync_Keys_ReturnMatchedEntitiesAsync()
    {
        // Arrange
        var blogs = new List<FakeBlog> { new() { Title = "1" }, new() { Title = "2" }, new() { Title = "3" } };
        var db = GetFakeDbContext();
        await db.AddRangeAsync(blogs);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        var got = await repository.GetRangeAsync(blogs.Take(2).Select(x => x.Id));

        // Assert
        Assert.Equivalent(blogs.Take(2).ToList(), got);
    }

    [Fact]
    public async Task GetRangeAsync_KeysNotInStore_ReturnEmptyListAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        var got = await repository.GetRangeAsync([1, 2]);

        // Assert
        Assert.Empty(got);
    }

    [Fact]
    public async Task GetRangeAsync_Include_LoadsNavigationAsync()
    {
        // Arrange
        var blogs = new List<FakeBlog> { new() { Posts = [new FakePost()] }, new() { Posts = [new FakePost()] } };
        const string dbName = nameof(GetRangeAsync_Include_LoadsNavigationAsync);
        var seedingDb = GetFakeDbContext(dbName);
        await seedingDb.AddRangeAsync(blogs);
        await seedingDb.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), GetFakeDbContext(dbName, false));

        // Act
        var got = await repository.GetRangeAsync(blogs.Select(x => x.Id), x => x.Posts);

        // Assert
        Assert.Equivalent(blogs.Select(x => x.Id).ToList(), got.Select(x => x.Id).ToList());
        Assert.All(got, x => Assert.NotEmpty(x.Posts));
    }

    [Fact]
    public async Task GetRangeAsync_StringBasedInclude_LoadsNavigationAsync()
    {
        // Arrange
        var blogs = new List<FakeBlog> { new() { Posts = [new FakePost()] }, new() { Posts = [new FakePost()] } };
        const string dbName = nameof(GetRangeAsync_StringBasedInclude_LoadsNavigationAsync);
        var seedingDb = GetFakeDbContext(dbName);
        await seedingDb.AddRangeAsync(blogs);
        await seedingDb.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), GetFakeDbContext(dbName, false));

        // Act
        var got = await repository.GetRangeAsync(blogs.Select(x => x.Id), new List<string> { nameof(FakeBlog.Posts) });

        // Assert
        Assert.Equivalent(blogs.Select(x => x.Id).ToList(), got.Select(x => x.Id).ToList());
        Assert.All(got, x => Assert.NotEmpty(x.Posts));
    }

    [Fact]
    public async Task DeleteAsync_SoftDelete_SetDeletedAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var blog = new FakeBlog();
        await db.AddAsync(blog);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        var deleted = await repository.DeleteAsync(blog);

        // Assert
        Assert.True(deleted.Deleted);
        Assert.Equal(EntityState.Detached, db.Entry(blog).State);
        var stored = await db.Set<FakeBlog>().AsNoTracking().SingleAsync(x => x.Id == blog.Id);
        Assert.True(stored.Deleted);
    }

    [Fact]
    public async Task DeleteAsync_HardDelete_RemoveEntityAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var blog = new FakeBlog();
        await db.AddAsync(blog);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        var deleted = await repository.DeleteAsync(blog, softDelete: false);

        // Assert
        Assert.False(deleted.Deleted);
        Assert.Equal(EntityState.Detached, db.Entry(blog).State);
        var stored = await db.Set<FakeBlog>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == blog.Id);
        Assert.Null(stored);
    }

    [Fact]
    public async Task DeleteAsync_UntrackedEntity_SoftDeleteStillSavedAsync()
    {
        // Arrange
        const string dbName = nameof(DeleteAsync_UntrackedEntity_SoftDeleteStillSavedAsync);
        var seedingDb = GetFakeDbContext(dbName);
        var blog = new FakeBlog();
        await seedingDb.AddAsync(blog);
        await seedingDb.SaveChangesAsync();
        var db = GetFakeDbContext(dbName, false);
        var repository = new TestRepository(Substitute.For<IMediator>(), db);
        var untracked = new FakeBlog { Id = blog.Id };

        // Act
        await repository.DeleteAsync(untracked);

        // Assert
        Assert.Equal(EntityState.Detached, db.Entry(untracked).State);
        var stored = await db.Set<FakeBlog>().AsNoTracking().SingleAsync(x => x.Id == blog.Id);
        Assert.True(stored.Deleted);
    }

    [Fact]
    public async Task DeleteRangeAsync_SoftDelete_SetDeletedAsync()
    {
        // Arrange
        var blogs = new List<FakeBlog> { new(), new(), new() };
        var db = GetFakeDbContext();
        await db.AddRangeAsync(blogs);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        var deleted = await repository.DeleteRangeAsync(blogs.Take(2));

        // Assert
        Assert.Equal(2, deleted.Count);
        Assert.All(deleted, x => Assert.True(x.Deleted));
        Assert.All(deleted, x => Assert.Equal(EntityState.Detached, db.Entry(x).State));
        var stored = await db.Set<FakeBlog>().AsNoTracking().ToListAsync();
        Assert.Equal(2, stored.Count(x => x.Deleted));
        Assert.Single(stored, x => x.Deleted == false);
    }

    [Fact]
    public async Task DeleteRangeAsync_HardDelete_RemoveEntitiesAsync()
    {
        // Arrange
        var blogs = new List<FakeBlog> { new(), new(), new() };
        var db = GetFakeDbContext();
        await db.AddRangeAsync(blogs);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        var deleted = await repository.DeleteRangeAsync(blogs.Take(2), softDelete: false);

        // Assert
        Assert.Equal(2, deleted.Count);
        Assert.All(deleted, x => Assert.Equal(EntityState.Detached, db.Entry(x).State));
        var stored = await db.Set<FakeBlog>().AsNoTracking().ToListAsync();
        var storedIds = stored.Select(x => x.Id).ToList();
        Assert.Equivalent(blogs.Skip(2).Select(x => x.Id).ToList(), storedIds);
    }

    [Fact]
    public async Task DeleteAsync_EntityNotSoftDeletable_ThrowAsync()
    {
        // Arrange
        var repository = new TestArchiveRepository(Substitute.For<IMediator>(), GetFakeDbContext());

        // Act
        var act = () => repository.DeleteAsync(new FakeArchive());

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(act);
    }

    [Fact]
    public async Task DeleteRangeAsync_EntityNotSoftDeletable_ThrowAsync()
    {
        // Arrange
        var repository = new TestArchiveRepository(Substitute.For<IMediator>(), GetFakeDbContext());

        // Act
        var act = () => repository.DeleteRangeAsync([new FakeArchive()]);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(act);
    }

    [Fact]
    public async Task SaveEntitiesAsync_CallBeforeUpdateForRelatedEntity_UpdateDateUpdatedAsync()
    {
        // Arrange
        var entity = new EntityGenerator<FakeBlog>(new FakeBlog())
            .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1))
            .HasManyForEachEntity(
                x => x.Posts,
                x => x.Blog,
                new EntityGenerator<FakePost>(new FakePost())
                    .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1)))
            .GenerateSingle();
        var db = GetFakeDbContext();
        db.Add(entity);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        entity.Title = "new title";
        entity.Posts.ForEach(x => x.Title = "new title");
        await repository.UpdateAsync(entity);

        // Assert
        Assert.True(entity.DateUpdated > DateTimeOffset.Now.AddDays(-1));
        Assert.All(entity.Posts, post => Assert.True(post.DateUpdated > DateTimeOffset.Now.AddDays(-1)));
    }

    [Fact]
    public async Task SaveEntitiesAsync_DispatchEntityDomainEvents_DispatchAllAsync()
    {
        // Arrange
        var entity = new EntityGenerator<FakeBlog>(new FakeBlog())
            .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1))
            .HasManyForEachEntity(
                x => x.Posts,
                x => x.Blog,
                new EntityGenerator<FakePost>(new FakePost()).Setup(x
                    => x.DateUpdated = DateTimeOffset.Now.AddDays(-1)))
            .GenerateSingle();
        var db = GetFakeDbContext();
        db.Add(entity);
        await db.SaveChangesAsync();
        var mediator = Substitute.For<IMediator>();
        var repository = new TestRepository(mediator, db);

        // Act
        entity.Title = "new title";
        entity.AddDomainEvent(new FakeDomainEvent(entity.Id, 1));
        entity.AddDomainEvent(id => new FakeDomainEvent(id, 2));
        await repository.UpdateAsync(entity);

        // Assert
        await mediator.Received(1).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d!).FakeValue == 1),
            Arg.Any<CancellationToken>());
        await mediator.Received(1).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d!).FakeValue == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveEntitiesAsync_DispatchRelatedEntityDomainEvents_DispatchAllAsync()
    {
        // Arrange
        var entity = new EntityGenerator<FakeBlog>(new FakeBlog())
            .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1))
            .HasManyForEachEntity(
                x => x.Posts,
                x => x.Blog,
                new EntityGenerator<FakePost>(new FakePost()).Setup(x
                    => x.DateUpdated = DateTimeOffset.Now.AddDays(-1)))
            .GenerateSingle();
        var db = GetFakeDbContext();
        db.Add(entity);
        await db.SaveChangesAsync();
        var mediator = Substitute.For<IMediator>();
        var repository = new TestRepository(mediator, db);

        // Act
        entity.Title = "new title";
        var firstPost = entity.Posts.First();
        firstPost.AddDomainEvent(new FakeDomainEvent(firstPost.Id, 1));
        firstPost.AddDomainEvent(id => new FakeDomainEvent(id, 2));
        await repository.UpdateAsync(entity);

        // Assert
        await mediator.Received(1).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d!).FakeValue == 1),
            Arg.Any<CancellationToken>());
        await mediator.Received(1).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d!).FakeValue == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveEntitiesAsync_DispatchEntityDomainEventsWithGeneratedId_DispatchAllAsync()
    {
        // Arrange
        var entity = new EntityGenerator<FakeBlog>(new FakeBlog())
            .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1))
            .HasManyForEachEntity(
                x => x.Posts,
                x => x.Blog,
                new EntityGenerator<FakePost>(new FakePost()).Setup(x
                    => x.DateUpdated = DateTimeOffset.Now.AddDays(-1)))
            .GenerateSingle();
        var db = GetFakeDbContext();
        var mediator = Substitute.For<IMediator>();
        var repository = new TestRepository(mediator, db);

        // Act
        entity.AddDomainEvent(id => new FakeDomainEvent(id, 1));
        entity.Posts.ForEach(x => x.AddDomainEvent(id => new FakeDomainEvent(id, 2)));
        await repository.AddAsync(entity);

        // Assert
        await mediator.Received(1).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d!).Id != 0 && ((FakeDomainEvent)d).FakeValue == 1),
            Arg.Any<CancellationToken>());
        await mediator.Received(entity.Posts.Count).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d!).Id != 0 && ((FakeDomainEvent)d).FakeValue == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveEntitiesAsync_DispatchEntityDomainEventsWithMultipleExceptions_ThrowAggregateExceptionsAsync()
    {
        // Arrange
        var entity = new EntityGenerator<FakeBlog>(new FakeBlog())
            .Setup(x => x.DateUpdated = DateTimeOffset.Now.AddDays(-1))
            .HasManyForEachEntity(
                x => x.Posts,
                x => x.Blog,
                new EntityGenerator<FakePost>(new FakePost()).Setup(x
                    => x.DateUpdated = DateTimeOffset.Now.AddDays(-1)))
            .GenerateSingle();
        var db = GetFakeDbContext();
        var mediator = Substitute.For<IMediator>();
        mediator.Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>())
            .ThrowsAsync<ArgumentException>();
        var repository = new TestRepository(mediator, db);

        // Act
        entity.AddDomainEvent(id => new FakeDomainEvent(id, 1));
        entity.Posts.ForEach(x => x.AddDomainEvent(id => new FakeDomainEvent(id, 2)));
        var act = async () => await repository.AddAsync(entity);

        // Assert
        var eventCount = 1 + entity.Posts.Count;
        var exception = await Assert.ThrowsAsync<AggregateException>(act);
        Assert.Equal(eventCount, exception.InnerExceptions.Count);
        await mediator.Received(1).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d!).Id != 0 && ((FakeDomainEvent)d).FakeValue == 1),
            Arg.Any<CancellationToken>());
        await mediator.Received(entity.Posts.Count).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d!).Id != 0 && ((FakeDomainEvent)d).FakeValue == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveEntitiesAsync_DomainEventRaisedInHandler_DispatchedInSameSaveAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        TestArchiveRepository? archiveRepository = null;
        var spy = new DomainEventMediatorSpy(
            e =>
            {
                if (((FakeDomainEvent)e).FakeValue == 1)
                {
                    var archive = new FakeArchive();
                    archive.AddDomainEvent(new FakeDomainEvent(1, 2));
                    // ReSharper disable once AccessToModifiedClosure
                    archiveRepository!.UnitOfWork.Add(archive);
                }

                return Task.CompletedTask;
            });
        var repository = new TestRepository(spy.Mediator, db);
        archiveRepository = new TestArchiveRepository(spy.Mediator, db);
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(0, 1));
        repository.UnitOfWork.Add(blog);

        // Act
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal([1, 2], spy.Published.Cast<FakeDomainEvent>().Select(x => x.FakeValue).ToList());
        Assert.Equal(1, db.Set<FakeArchive>().Count());
    }

    [Fact]
    public async Task AddAsync_DomainEventRaisedInHandler_DispatchedInSameSaveAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        TestArchiveRepository? archiveRepository = null;
        var spy = new DomainEventMediatorSpy(
            e =>
            {
                if (((FakeDomainEvent)e).FakeValue == 1)
                {
                    var archive = new FakeArchive();
                    archive.AddDomainEvent(new FakeDomainEvent(1, 2));
                    archiveRepository!.UnitOfWork.Add(archive);
                }

                return Task.CompletedTask;
            });
        var repository = new TestRepository(spy.Mediator, db);
        archiveRepository = new TestArchiveRepository(spy.Mediator, db);
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(0, 1));

        // Act
        await repository.AddAsync(blog);

        // Assert
        Assert.Equal([1, 2], spy.Published.Cast<FakeDomainEvent>().Select(x => x.FakeValue).ToList());
        Assert.Equal(1, db.Set<FakeArchive>().Count());
    }

    [Fact]
    public async Task UpdateAsync_HandlerStagesChanges_StagedChangesSavedAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var blog = new FakeBlog();
        db.Add(blog);
        await db.SaveChangesAsync();
        TestArchiveRepository? archiveRepository = null;
        var spy = new DomainEventMediatorSpy(
            _ =>
            {
                archiveRepository!.UnitOfWork.Add(new FakeArchive());
                return Task.CompletedTask;
            });
        var repository = new TestRepository(spy.Mediator, db);
        archiveRepository = new TestArchiveRepository(spy.Mediator, db);
        blog.AddDomainEvent(new FakeDomainEvent(blog.Id, 1));

        // Act
        await repository.UpdateAsync(blog);

        // Assert
        Assert.Single(spy.Published);
        Assert.Equal(1, db.Set<FakeArchive>().Count());
    }

    [Fact]
    public async Task AddAsync_PlainDomainEvent_DispatchesAsync()
    {
        // Arrange
        var spy = new DomainEventMediatorSpy();
        var repository = new TestRepository(spy.Mediator, GetFakeDbContext());
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakePlainDomainEvent(1));

        // Act
        await repository.AddAsync(blog);

        // Assert
        Assert.Contains(spy.Published, x => x is FakePlainDomainEvent);
    }

    [Fact]
    public async Task DeleteAsync_HardDeleteWithDomainEvent_DispatchesEventAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var blog = new FakeBlog();
        db.Add(blog);
        await db.SaveChangesAsync();
        var spy = new DomainEventMediatorSpy();
        var repository = new TestRepository(spy.Mediator, db);
        blog.AddDomainEvent(new FakeDomainEvent(blog.Id, 1));

        // Act
        await repository.DeleteAsync(blog, softDelete: false);

        // Assert
        Assert.Single(spy.Published);
    }

    [Fact]
    public async Task UnitOfWorkDelete_HardDeleteWithDomainEvent_DispatchesEventAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var blog = new FakeBlog();
        db.Add(blog);
        await db.SaveChangesAsync();
        var spy = new DomainEventMediatorSpy();
        var repository = new TestRepository(spy.Mediator, db);
        blog.AddDomainEvent(new FakeDomainEvent(blog.Id, 1));

        // Act
        repository.UnitOfWork.Delete(blog);
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Single(spy.Published);
        Assert.False(db.Set<FakeBlog>().AsNoTracking().Any(x => x.Id == blog.Id));
    }

    [Fact]
    public async Task UnitOfWorkDelete_SoftDelete_SetDeletedAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var blog = new FakeBlog();
        db.Add(blog);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);

        // Act
        repository.UnitOfWork.Delete(blog, softDelete: true);
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.True(blog.Deleted);
        Assert.True(db.Set<FakeBlog>().AsNoTracking().Single().Deleted);
    }

    [Fact]
    public async Task UnitOfWorkDelete_SoftDeleteEntityNotSoftDeletable_ThrowAsync()
    {
        // Arrange
        var repository = new TestArchiveRepository(Substitute.For<IMediator>(), GetFakeDbContext());

        // Act
        var act = () => repository.UnitOfWork.Delete(new FakeArchive(), softDelete: true);

        // Assert
        Assert.Throws<InvalidOperationException>(act);
    }

    [Fact]
    public async Task SaveEntitiesAsync_ThroughNonGenericUnitOfWork_CommitsAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);
        IUnitOfWork unitOfWork = repository.UnitOfWork;
        repository.UnitOfWork.Add(new FakeBlog());

        // Act
        await unitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, db.Set<FakeBlog>().Count());
    }

    [Fact]
    public async Task UpdateAsync_HandlerRaisesDomainEventEndlessly_ThrowAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var blog = new FakeBlog();
        db.Add(blog);
        await db.SaveChangesAsync();
        var spy = new DomainEventMediatorSpy(
            _ =>
            {
                blog.AddDomainEvent(new FakeDomainEvent(blog.Id, 99));
                return Task.CompletedTask;
            });
        var repository = new TestRepository(spy.Mediator, db);
        blog.AddDomainEvent(new FakeDomainEvent(blog.Id, 1));

        // Act
        var act = () => repository.UpdateAsync(blog);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(act);
        Assert.Equal(10, spy.Published.Count);
    }

    [Fact]
    public async Task SaveEntitiesAsync_CancellationToken_PassedToHandlersAsync()
    {
        // Arrange
        var spy = new DomainEventMediatorSpy();
        var repository = new TestRepository(spy.Mediator, GetFakeDbContext());
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(0, 1));
        repository.UnitOfWork.Add(blog);
        using var cts = new CancellationTokenSource();

        // Act
        var rows = await repository.UnitOfWork.SaveEntitiesAsync(cts.Token);

        // Assert
        Assert.True(spy.LastToken?.CanBeCanceled);
        Assert.Equal(1, rows);
    }

    [Fact]
    public async Task UnitOfWorkAttach_NoTrackingEntity_ModificationsSavedAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var seeded = new FakeBlog { Title = "original", Posts = [new FakePost { Title = "post" }] };
        db.Add(seeded);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);
        var loaded = await repository.GetNoTrackingQueryable<FakeBlog>().Include(x => x.Posts).SingleAsync(x => x.Id == seeded.Id);
        repository.UnitOfWork.Attach(loaded);

        // Act
        loaded.Title = "changed";
        loaded.Posts[0].Title = "post changed";
        var rows = await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(2, rows);
        var stored = await db.Set<FakeBlog>().AsNoTracking().Include(x => x.Posts).SingleAsync(x => x.Id == seeded.Id);
        Assert.Equal("changed", stored.Title);
        Assert.Equal("post changed", stored.Posts[0].Title);
    }

    [Fact]
    public async Task UnitOfWorkAttach_ModifiedBeforeAttach_ChangesNotDetectedAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var seeded = new FakeBlog { Title = "original" };
        db.Add(seeded);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);
        var loaded = await repository.GetNoTrackingQueryable<FakeBlog>().SingleAsync(x => x.Id == seeded.Id);
        loaded.Title = "changed";

        // Act
        repository.UnitOfWork.Attach(loaded);
        var rows = await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(0, rows);
        Assert.Equal("original", db.Set<FakeBlog>().AsNoTracking().Single(x => x.Id == seeded.Id).Title);
    }

    [Fact]
    public async Task UnitOfWorkDiscardChanges_AddedModifiedDeletedEntities_RevertedAsync()
    {
        // Arrange
        var db = GetFakeDbContext();
        var blog = new FakeBlog { Title = "original" };
        var toDelete = new FakeBlog { Title = "to delete" };
        await db.AddRangeAsync(blog, toDelete);
        await db.SaveChangesAsync();
        var repository = new TestRepository(Substitute.For<IMediator>(), db);
        var added = new FakeBlog { Title = "added" };
        repository.UnitOfWork.Add(added);
        blog.Title = "modified";
        blog.AddDomainEvent(new FakeDomainEvent(blog.Id, 1));
        repository.UnitOfWork.Delete(toDelete);

        // Act
        repository.UnitOfWork.DiscardChanges();

        // Assert
        Assert.Equal(EntityState.Detached, db.Entry(added).State);
        Assert.Equal(EntityState.Unchanged, db.Entry(blog).State);
        Assert.Equal("original", blog.Title);
        Assert.Empty(blog.DomainEvents!);
        Assert.Equal(EntityState.Unchanged, db.Entry(toDelete).State);
        var rows = await repository.UnitOfWork.SaveChangesAsync();
        Assert.Equal(0, rows);
    }
}

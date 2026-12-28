using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.MongoDb;
using Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;
using MediatR;
using MongoDB.Driver;
using NSubstitute;

namespace Cnblogs.Architecture.UnitTests.Infrastructure.MongoDb;

public class MongoBaseRepositoryTests
{
    private static IMongoCollection<FakeBlog> GetBlogCollection(TestMongoRepository repository)
    {
        return repository.MongoDbContext.MongoDatabaseMock.GetCollection<FakeBlog>(string.Empty);
    }

    private static IMongoCollection<FakeArchive> GetArchiveCollection(TestMongoRepository repository)
    {
        return repository.MongoDbContext.MongoDatabaseMock.GetCollection<FakeArchive>(string.Empty);
    }

    private static MongoBaseRepository<FakeMongoDbContext, FakeArchive, int> GetArchiveRepository(
        TestMongoRepository repository)
    {
        return new MongoBaseRepository<FakeMongoDbContext, FakeArchive, int>(
            repository.MongoDbContext,
            repository.MediatorMock);
    }

    private static List<WriteModel<T>> ReceivedWriteModels<T>(IMongoCollection<T> collection)
    {
        return collection.ReceivedCalls()
            .Where(x => x.GetMethodInfo().Name == nameof(IMongoCollection<T>.BulkWriteAsync))
            .SelectMany(x => x.GetArguments().OfType<IEnumerable<WriteModel<T>>>().SelectMany(models => models))
            .ToList();
    }

    private static int ReceivedBulkWriteCount<T>(IMongoCollection<T> collection, bool withSession)
    {
        return collection.ReceivedCalls()
            .Count(x => x.GetMethodInfo().Name == nameof(IMongoCollection<T>.BulkWriteAsync)
                        && x.GetArguments().OfType<IClientSessionHandle>().Any() == withSession);
    }

    private static List<FakeBlog> CreateBlogs(int count)
    {
        return Enumerable.Range(1, count).Select(i => new FakeBlog { Id = i }).ToList();
    }

    private static void OnPublish(TestMongoRepository repository, Func<IDomainEvent, Task> handler)
    {
        repository.MediatorMock.Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>())
            .Returns(async ci => await handler(ci.Arg<IDomainEvent>()));
    }

    [Fact]
    public async Task AddAsync_WithDomainEvent_SaveThenPublishAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var response = await repository.AddAsync(blog);

        // Assert
        Assert.NotNull(response);
        Assert.IsType<InsertOneModel<FakeBlog>>(Assert.Single(ReceivedWriteModels(GetBlogCollection(repository))));
        await repository.MediatorMock.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddRangeAsync_WithDomainEvent_SaveThenPublishAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blogs = CreateBlogs(10);
        blogs.ForEach(x => x.AddDomainEvent(new FakeDomainEvent(1, 1)));

        // Act
        var response = await repository.AddRangeAsync(blogs);

        // Assert
        Assert.Equal(blogs.Count, response.Count);
        var models = ReceivedWriteModels(GetBlogCollection(repository));
        Assert.Equal(blogs.Count, models.Count);
        Assert.All(models, x => Assert.IsType<InsertOneModel<FakeBlog>>(x));
        await repository.MediatorMock.Received(blogs.Count)
            .Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddRangeAsync_DuplicateKeys_ThrowAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        List<FakeBlog> blogs = [new(), new()];

        // Act
        var act = () => repository.AddRangeAsync(blogs);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(act);
        Assert.Empty(ReceivedWriteModels(GetBlogCollection(repository)));
    }

    [Fact]
    public async Task DeleteAsync_SoftDeleteWithDomainEvent_SaveThenPublishAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var response = await repository.DeleteAsync(blog);

        // Assert
        Assert.NotNull(response);
        Assert.True(response.Deleted);
        Assert.IsType<ReplaceOneModel<FakeBlog>>(Assert.Single(ReceivedWriteModels(GetBlogCollection(repository))));
        await repository.MediatorMock.Received().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_HardDeleteWithDomainEvent_SaveThenPublishAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var response = await repository.DeleteAsync(blog, softDelete: false);

        // Assert
        Assert.NotNull(response);
        Assert.False(response.Deleted);
        Assert.IsType<DeleteManyModel<FakeBlog>>(Assert.Single(ReceivedWriteModels(GetBlogCollection(repository))));
        await repository.MediatorMock.Received().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteRangeAsync_SoftDeleteWithDomainEvent_SaveThenPublishAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blogs = CreateBlogs(10);
        blogs.ForEach(x => x.AddDomainEvent(new FakeDomainEvent(1, 1)));

        // Act
        var response = await repository.DeleteRangeAsync(blogs);

        // Assert
        Assert.Equal(blogs.Count, response.Count);
        Assert.All(response, x => Assert.True(x.Deleted));
        var models = ReceivedWriteModels(GetBlogCollection(repository));
        Assert.Equal(blogs.Count, models.Count);
        Assert.All(models, x => Assert.IsType<ReplaceOneModel<FakeBlog>>(x));
        await repository.MediatorMock.Received(blogs.Count)
            .Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteRangeAsync_HardDeleteWithDomainEvent_SaveThenPublishAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blogs = CreateBlogs(10);
        blogs.ForEach(x => x.AddDomainEvent(new FakeDomainEvent(1, 1)));

        // Act
        var response = await repository.DeleteRangeAsync(blogs, softDelete: false);

        // Assert
        Assert.Equal(blogs.Count, response.Count);
        Assert.All(response, x => Assert.False(x.Deleted));
        Assert.IsType<DeleteManyModel<FakeBlog>>(Assert.Single(ReceivedWriteModels(GetBlogCollection(repository))));
        await repository.MediatorMock.Received(blogs.Count)
            .Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_EntityNotSoftDeletable_ThrowAsync()
    {
        // Arrange
        var repository = new MongoBaseRepository<FakeMongoDbContext, FakeArchive, int>(
            new FakeMongoDbContext(),
            Substitute.For<IMediator>());

        // Act
        var act = () => repository.DeleteAsync(new FakeArchive());

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(act);
    }

    [Fact]
    public async Task DeleteRangeAsync_EntityNotSoftDeletable_ThrowAsync()
    {
        // Arrange
        var repository = new MongoBaseRepository<FakeMongoDbContext, FakeArchive, int>(
            new FakeMongoDbContext(),
            Substitute.For<IMediator>());

        // Act
        var act = () => repository.DeleteRangeAsync([new FakeArchive()]);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(act);
    }

    [Fact]
    public async Task UpdateAsync_WithDomainEvent_SaveThenPublishAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var response = await repository.UpdateAsync(blog);

        // Assert
        Assert.NotNull(response);
        Assert.IsType<ReplaceOneModel<FakeBlog>>(Assert.Single(ReceivedWriteModels(GetBlogCollection(repository))));
        await repository.MediatorMock.Received().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateRangeAsync_WithDomainEvent_SaveThenPublishAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blogs = CreateBlogs(10);
        blogs.ForEach(x => x.AddDomainEvent(new FakeDomainEvent(1, 1)));

        // Act
        var response = await repository.UpdateRangeAsync(blogs);

        // Assert
        Assert.Equal(blogs.Count, response.Count());
        var models = ReceivedWriteModels(GetBlogCollection(repository));
        Assert.Equal(blogs.Count, models.Count);
        Assert.All(models, x => Assert.IsType<ReplaceOneModel<FakeBlog>>(x));
        await repository.MediatorMock.Received(blogs.Count)
            .Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateRangeAsync_DuplicateKeys_ThrowAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        List<FakeBlog> blogs = [new() { Id = 1 }, new() { Id = 1 }];

        // Act
        var act = () => repository.UpdateRangeAsync(blogs);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(act);
        Assert.Empty(ReceivedWriteModels(GetBlogCollection(repository)));
    }

    [Fact]
    public async Task UpdateRangeAsync_ContainsEntityWithClearedDomainEvents_SaveThenPublishAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var cleared = new FakeBlog { Id = 1 };
        cleared.AddDomainEvent(new FakeDomainEvent(1, 1));
        await repository.UpdateAsync(cleared);
        var fresh = new FakeBlog { Id = 2 };
        fresh.AddDomainEvent(new FakeDomainEvent(2, 1));
        repository.MediatorMock.ClearReceivedCalls();
        GetBlogCollection(repository).ClearReceivedCalls();

        // Act
        await repository.UpdateRangeAsync([cleared, fresh]);

        // Assert
        Assert.Equal(2, ReceivedWriteModels(GetBlogCollection(repository)).Count);
        await repository.MediatorMock.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_Insert_CommitAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var uow = repository.UnitOfWork;
        uow.Add(blog);
        var response = await uow.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, response);
        await repository.MongoDbContext.ClientSessionHandleMock.Received(1)
            .CommitTransactionAsync(Arg.Any<CancellationToken>());
        await GetBlogCollection(repository).Received(1)
            .BulkWriteAsync(
                Arg.Any<IClientSessionHandle>(),
                Arg.Any<IEnumerable<WriteModel<FakeBlog>>>(),
                Arg.Any<BulkWriteOptions>(),
                Arg.Any<CancellationToken>());
        await repository.MediatorMock.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_InsertThenRemove_NoChangeAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var uow = repository.UnitOfWork;
        uow.Add(blog);
        uow.Delete(blog);
        var response = await uow.SaveEntitiesAsync();

        // Assert
        Assert.Equal(0, response);
        await GetBlogCollection(repository).Received(0)
            .BulkWriteAsync(
                Arg.Any<IClientSessionHandle>(),
                Arg.Any<IEnumerable<WriteModel<FakeBlog>>>(),
                Arg.Any<BulkWriteOptions>(),
                Arg.Any<CancellationToken>());
        await repository.MediatorMock.Received(0).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_DeleteThenInsert_UpdateAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var uow = repository.UnitOfWork;
        uow.Delete(blog);
        uow.Add(blog);
        var response = await uow.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, response);
        await GetBlogCollection(repository).Received(1)
            .BulkWriteAsync(
                Arg.Any<IClientSessionHandle>(),
                Arg.Is<IEnumerable<WriteModel<FakeBlog>>>(y => y!.Any(z => z is ReplaceOneModel<FakeBlog>)),
                Arg.Any<BulkWriteOptions>(),
                Arg.Any<CancellationToken>());
        await repository.MediatorMock.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Uow_DeleteThenUpdate_Throw()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var uow = repository.UnitOfWork;
        uow.Delete(blog);
        var act = () => uow.Update(blog);

        // Assert
        Assert.Throws<InvalidOperationException>(act);
    }

    [Fact]
    public void Uow_UpdateThenInsert_Throw()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var uow = repository.UnitOfWork;
        uow.Update(blog);
        var act = () => uow.Add(blog);

        // Assert
        Assert.Throws<InvalidOperationException>(act);
    }

    [Fact]
    public async Task Uow_DeleteWithDomainEvent_CommitAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog();
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var uow = repository.UnitOfWork;
        uow.Delete(blog);
        var response = await uow.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, response);
        await repository.MongoDbContext.ClientSessionHandleMock.Received(1)
            .CommitTransactionAsync(Arg.Any<CancellationToken>());
        await GetBlogCollection(repository).Received(1)
            .BulkWriteAsync(
                Arg.Any<IClientSessionHandle>(),
                Arg.Any<IEnumerable<WriteModel<FakeBlog>>>(),
                Arg.Any<BulkWriteOptions>(),
                Arg.Any<CancellationToken>());
        await repository.MediatorMock.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_Delete_SoftDelete_SetDeletedAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1 };

        // Act
        repository.UnitOfWork.Delete(blog, softDelete: true);
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.True(blog.Deleted);
        Assert.IsType<ReplaceOneModel<FakeBlog>>(Assert.Single(ReceivedWriteModels(GetBlogCollection(repository))));
    }

    [Fact]
    public async Task Uow_Delete_SoftDeleteEntityNotSoftDeletable_ThrowAsync()
    {
        // Arrange
        var repository = GetArchiveRepository(new TestMongoRepository());

        // Act
        var act = () => repository.UnitOfWork.Delete(new FakeArchive(), softDelete: true);

        // Assert
        Assert.Throws<InvalidOperationException>(act);
    }

    [Fact]
    public async Task Uow_SaveEntities_CalledTwice_WriteOnceAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var uow = repository.UnitOfWork;
        uow.Add(blog);
        await uow.SaveEntitiesAsync();
        await uow.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, ReceivedBulkWriteCount(GetBlogCollection(repository), withSession: true));
        await repository.MediatorMock.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_SaveEntities_EntityWithClearedDomainEvents_SaveAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));
        await repository.UpdateAsync(blog);
        repository.MediatorMock.ClearReceivedCalls();

        // Act
        repository.UnitOfWork.Update(blog);
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, ReceivedBulkWriteCount(GetBlogCollection(repository), withSession: true));
        await repository.MediatorMock.Received(0).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_SaveEntities_EntityWithClearedDeferredDomainEvents_SaveAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 2 };
        blog.AddDomainEvent(id => new FakeDomainEvent(id, 1));
        await repository.UpdateAsync(blog);
        repository.MediatorMock.ClearReceivedCalls();

        // Act
        repository.UnitOfWork.Update(blog);
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, ReceivedBulkWriteCount(GetBlogCollection(repository), withSession: true));
        await repository.MediatorMock.Received(0).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_SaveChangesThenSaveEntities_WriteOnceAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        var uow = repository.UnitOfWork;
        uow.Add(blog);
        await uow.SaveChangesAsync();
        await uow.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, ReceivedBulkWriteCount(GetBlogCollection(repository), withSession: true));
        await repository.MediatorMock.Received(0).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_SaveEntities_TwoRepositories_CommitAllAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var archiveRepository = GetArchiveRepository(repository);

        // Act
        repository.UnitOfWork.Add(new FakeBlog { Id = 1 });
        archiveRepository.UnitOfWork.Add(new FakeArchive { Id = 1 });
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, ReceivedBulkWriteCount(GetBlogCollection(repository), withSession: true));
        Assert.Equal(1, ReceivedBulkWriteCount(GetArchiveCollection(repository), withSession: true));
        await repository.MongoDbContext.ClientSessionHandleMock.Received(1)
            .CommitTransactionAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_SaveEntities_DomainEventRaisedInHandler_DispatchedInSameSaveAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var archiveRepository = GetArchiveRepository(repository);
        OnPublish(
            repository,
            e =>
            {
                if (((FakeDomainEvent)e).FakeValue == 1)
                {
                    var archive = new FakeArchive { Id = 1 };
                    archive.AddDomainEvent(new FakeDomainEvent(1, 2));
                    archiveRepository.UnitOfWork.Add(archive);
                }

                return Task.CompletedTask;
            });
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        repository.UnitOfWork.Add(blog);
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        await repository.MediatorMock.Received(1).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d).FakeValue == 1),
            Arg.Any<CancellationToken>());
        await repository.MediatorMock.Received(1).Publish(
            Arg.Is<IDomainEvent>(d => ((FakeDomainEvent)d).FakeValue == 2),
            Arg.Any<CancellationToken>());
        Assert.Equal(1, ReceivedBulkWriteCount(GetArchiveCollection(repository), withSession: true));
    }

    [Fact]
    public async Task Uow_SaveEntities_HandlerCallsAddAsync_JoinTransactionAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var archiveRepository = GetArchiveRepository(repository);
        OnPublish(
            repository,
            async e =>
            {
                if (((FakeDomainEvent)e).FakeValue != 1)
                {
                    return;
                }

                var archive = new FakeArchive { Id = 1 };
                archive.AddDomainEvent(new FakeDomainEvent(1, 2));
                await archiveRepository.AddAsync(archive);
            });
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));

        // Act
        repository.UnitOfWork.Add(blog);
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, ReceivedBulkWriteCount(GetArchiveCollection(repository), withSession: true));
        Assert.Equal(0, ReceivedBulkWriteCount(GetArchiveCollection(repository), withSession: false));
        await repository.MongoDbContext.MongoClientMock.Received(1)
            .StartSessionAsync(Arg.Any<ClientSessionOptions>(), Arg.Any<CancellationToken>());
        await repository.MongoDbContext.ClientSessionHandleMock.Received(1)
            .CommitTransactionAsync(Arg.Any<CancellationToken>());
        await repository.MediatorMock.Received(2).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_SaveEntities_HandlerThrows_AbortTransactionAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        repository.MongoDbContext.ClientSessionHandleMock.IsInTransaction.Returns(true);
        OnPublish(repository, _ => throw new InvalidOperationException("handler fails"));
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));
        repository.UnitOfWork.Add(blog);

        // Act
        var act = () => repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        await Assert.ThrowsAsync<AggregateException>(act);
        await repository.MongoDbContext.ClientSessionHandleMock.Received(1).AbortTransactionAsync();
        await repository.MongoDbContext.ClientSessionHandleMock.Received(0)
            .CommitTransactionAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_SaveEntities_HandlerStagesThenThrows_PendingChangesDiscardedAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var archiveRepository = GetArchiveRepository(repository);
        OnPublish(
            repository,
            _ =>
            {
                archiveRepository.UnitOfWork.Add(new FakeArchive { Id = 1 });
                throw new InvalidOperationException("handler fails");
            });
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));
        repository.UnitOfWork.Add(blog);

        // Act
        await Assert.ThrowsAsync<AggregateException>(() => repository.UnitOfWork.SaveEntitiesAsync());
        var rows = await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        // 处理器暂存的更改随失败一起丢弃，之后的保存不会把它们写入。
        Assert.Equal(0, rows);
        Assert.Equal(0, ReceivedBulkWriteCount(GetArchiveCollection(repository), withSession: true));
        Assert.Equal(1, ReceivedBulkWriteCount(GetBlogCollection(repository), withSession: true));
    }

    [Fact]
    public async Task Uow_SaveEntities_PlainDomainEvent_DispatchAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakePlainDomainEvent(1));
        repository.UnitOfWork.Add(blog);

        // Act
        await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        await repository.MediatorMock.Received(1).Publish(
            Arg.Is<IDomainEvent>(d => d is FakePlainDomainEvent),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uow_SaveEntities_CancellationToken_PassedToHandlerAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        CancellationToken? receivedToken = null;
        repository.MediatorMock.Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                receivedToken = ci.Arg<CancellationToken>();
                return Task.CompletedTask;
            });
        var blog = new FakeBlog { Id = 1 };
        blog.AddDomainEvent(new FakeDomainEvent(1, 1));
        repository.UnitOfWork.Add(blog);

        // Act
        await repository.UnitOfWork.SaveEntitiesAsync(new CancellationToken(canceled: true));

        // Assert
        Assert.True(receivedToken?.IsCancellationRequested);
    }

    [Fact]
    public async Task Uow_Attach_ReplaceOnSaveAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var blog = new FakeBlog { Id = 1, Title = "changed before attach" };
        repository.UnitOfWork.Attach(blog);

        // Act
        var rows = await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(1, rows);
        Assert.IsType<ReplaceOneModel<FakeBlog>>(Assert.Single(ReceivedWriteModels(GetBlogCollection(repository))));
    }

    [Fact]
    public async Task Uow_DiscardChanges_NothingWrittenAsync()
    {
        // Arrange
        var repository = new TestMongoRepository();
        var archiveRepository = GetArchiveRepository(repository);
        var added = new FakeBlog { Id = 1 };
        added.AddDomainEvent(new FakeDomainEvent(1, 1));
        repository.UnitOfWork.Add(added);
        repository.UnitOfWork.Update(new FakeBlog { Id = 2 });
        repository.UnitOfWork.Delete(new FakeBlog { Id = 3 });
        archiveRepository.UnitOfWork.Add(new FakeArchive { Id = 1 });

        // Act
        repository.UnitOfWork.DiscardChanges();
        var rows = await repository.UnitOfWork.SaveEntitiesAsync();

        // Assert
        Assert.Equal(0, rows);
        Assert.Empty(ReceivedWriteModels(GetBlogCollection(repository)));
        Assert.Empty(ReceivedWriteModels(GetArchiveCollection(repository)));
        await repository.MediatorMock.Received(0).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }
}

# How-to：把请求放到后台执行

**场景**：某项工作不需要让调用方等到完成，或者同一批操作会重复触发同一件工作。例如批量删除产品后每个产品都会发布删除事件，而每个事件都要去查一次品类是否变空。

先确认真的需要后台执行：入队以后工作从“请求返回前完成”变成“稍后完成”，调用方会看到这个时间差。**默认同步执行**；只有工作可以延后、且重复触发确实造成浪费时才用。

## 1. 把工作写成命令

后台任务就是普通的 CQRS 请求，不需要实现额外的接口。原来写在领域事件处理器里的逻辑搬进命令和它的处理器：

```csharp
// MyApp.Application/Commands/CleanupCatalogCategoriesCommand.cs
public record CleanupCatalogCategoriesCommand(int CatalogId, int CategoryId, bool ValidateOnly = false)
    : ICommand<CorpError>;

// MyApp.Application/Commands/CleanupCatalogCategoriesCommandHandler.cs
public class CleanupCatalogCategoriesCommandHandler(
    ICatalogCategoryRepository categoryRepository,
    ICatalogProductRepository productRepository)
    : ICommandHandler<CleanupCatalogCategoriesCommand, CorpError>
{
    /// <inheritdoc />
    public async Task<CommandResponse<CorpError>> Handle(
        CleanupCatalogCategoriesCommand request,
        CancellationToken cancellationToken)
    {
        // 原来的清理逻辑，处理器照常可以用 new Handler(仓储) 来测
        // ...
        return CommandResponse<CorpError>.Success();
    }
}
```

命令的 `ValidateOnly` 应为 `false`，否则处理器什么也不做。

## 2. 在领域事件处理器中入队

注入 `IBackgroundWorker`，调用 `EnqueueAsync`。第二个参数是去重键：

```csharp
public class CatalogCategoryCleanupHandler(IBackgroundWorker backgroundWorker)
    : IDomainEventHandler<CatalogProductDeletedDomainEvent>
{
    /// <inheritdoc />
    public Task Handle(CatalogProductDeletedDomainEvent notification, CancellationToken cancellationToken)
    {
        return backgroundWorker.EnqueueAsync(
            new CleanupCatalogCategoriesCommand(notification.CatalogId, notification.CategoryId),
            $"catalog-category-cleanup:{notification.CatalogId}-{notification.CategoryId}",
            cancellationToken);
    }
}
```

批量删除 500 个产品会发布 500 个事件，但同一个品类的清理只会在队列里排一次，其余的在入队时就被跳过（返回结果的 `Enqueued` 为 `false`）。

## 3. 注册

```csharp
builder.Services.AddCqrs(/*...*/)
    .AddBackgroundWorker(o => o.Capacity = 1000);   // 容量和保留期都可省略，默认 1000、5 分钟
```

**每个会用到 `IBackgroundWorker` 的宿主都要调用**。Api 和 Web 两个宿主扫描的是同一个 Application 程序集，只在一个宿主里注册，另一个宿主解析领域事件处理器时就会失败（开发环境下 `ValidateOnBuild` 会让应用直接启动不了）。

## 4. 查询状态与取消

`EnqueueAsync` 返回的 `BackgroundJobEnqueueResult` 带着这个任务的去重键。没有传入键时框架会生成一个 GUID，所以每个任务都有一个键可以用来查询：

```csharp
var queued = await backgroundWorker.EnqueueAsync(new RebuildSearchIndexCommand(categoryId));

// 稍后查询：状态是 Waiting、Running、Succeeded、Failed、Cancelled 之一
if (backgroundWorker.GetJob(queued.DeduplicationKey) is { Status: BackgroundJobStatus.Failed } job)
{
    logger.LogWarning("重建搜索索引失败：{Message}", job.ErrorMessage);
}

// 尽可能取消：还在等待时不再执行；正在执行时处理器会收到取消信号
backgroundWorker.TryCancel(queued.DeduplicationKey);
```

- `GetJob` 返回 `BackgroundJobInfo`：状态、排队的请求、入队/开始/结束时间和失败原因。同一个键入队过多次时，返回最近一次入队的任务；没有这个键，或者任务结束已经超过保留期时返回 `null`。
- 任务结束后默认保留 5 分钟供查询，之后清理（`AddBackgroundWorker(o => o.Retention = ...)`）。
- 处理器要响应 `CancellationToken` 才能在执行中被停下来：把令牌一路传给数据库调用和 `Task.Delay`，与处理 HTTP 请求被中止时的要求相同。任务因为取消信号而以 `OperationCanceledException` 结束时状态记为 `Cancelled`，不算失败。
- 想让前端跟进任务进度时，把查询包装成一个普通的 Query（例如 `GET /background-jobs/{deduplicationKey}`），把入队时拿到的键返回给前端即可。

## 去重键怎么选

- 键需要在**整个队列内**唯一，建议带上业务前缀：`catalog-category-cleanup:{catalogId}-{categoryId}`。不同类型的请求用了相同的键，会被当作同一件事而去重。
- 键由“这项工作关心什么”决定，而不是由触发它的事件决定：清理品类的工作关心的是品类，所以用品类 Id；用产品 Id 或事件 Id 等于没有去重。
- 不需要去重时不传键，框架会生成一个 GUID 并随结果返回，每个请求都会执行。

键在请求**出队时**释放，而不是执行结束时。所以一个清理还在执行时，如果这个品类又有产品被删除，新的清理会排在后面再执行一次，这次删除不会被漏掉。代价是批量删除同一个品类的产品时清理可能执行 2~3 次，多出来的那几次只是几条空查询。

## 执行方式与失败处理

- 严格依次执行（同一时刻只有一个），顺序与入队顺序一致。
- 每个请求在**新的依赖注入作用域**里经 `IMediator.Send` 执行：处理器拿到的是全新的 `DbContext`，`IValidatable`、Debug 日志等管道行为照常生效。
- 响应会被丢弃：失败的 `CommandResponse` 记 Warning（含错误信息），处理器抛异常记 Error，然后继续执行下一个。单个请求失败不会让后台服务或宿主停止。
- 队列满了以后 `EnqueueAsync` 会等待空位，不会丢请求或抛异常；等待期间可以用 `CancellationToken` 取消。

## 注意事项

- **入队时机与数据提交**：`Repository.UpdateAsync` / `UpdateRangeAsync` 等即时方法是先提交再派发领域事件，在这些事件处理器里入队的请求执行时读到的已经是提交后的数据。`SaveEntitiesAsync()` 的处理器在事务提交之前运行，在那里入队的请求可能在数据提交前就开始执行；需要读取已提交数据时，让这类事件只由即时方法触发，或者让命令容忍读到旧数据。
- **不持久化**：队列在进程内，进程重启或发布时还在排队的请求不会执行（停机时日志会记录剩余数量），任务的记录也不会保留。排队的命令应当能承受丢失，或者有别的机制兜底（例如定时任务）。
- **多实例**：各实例有自己的队列，去重、状态查询和取消都只在实例内生效。需要跨实例互斥时，让该命令同时实现 `ILockableRequest` 并注册分布式锁，后台执行同样生效。

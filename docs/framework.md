# 框架指南（自底向上）

本文自底向上介绍 Cnblogs.Architecture 各层包提供的能力与推荐用法。如果希望按任务查找做法（"如何实现一个命令"、"如何加缓存"），请从侧边栏的 How-to 系列文档开始，文末也有[任务导航](#任务导航)。

- [包总览](#包总览)
- [解决方案分层布局](#解决方案分层布局)
- [Domain 层](#domain-层)
- [Infrastructure 层](#infrastructure-层)
- [Application 层（CQRS）](#application-层cqrs)
- [DI 组装](#di-组装)
- [API 层](#api-层)
- [ServiceAgent](#serviceagent)
- [后台队列（IBackgroundWorker）](#后台队列ibackgroundworker)
- [集成事件（EventBus）](#集成事件eventbus)
- [AgentFramework（AI 工具集成）](#agentframeworkai-工具集成)
- [任务导航](#任务导航)

## 包总览

| 包 | 职责 |
| --- | --- |
| `Cnblogs.Architecture.Ddd.Domain.Abstractions` | 实体、聚合根、领域事件、仓储接口、ID/时间/随机数提供器 |
| `Cnblogs.Architecture.Ddd.Infrastructure.Abstractions` | 分页/游标分页/排序模型、缓存/锁/文件提供器抽象、HybridCache 默认实现 |
| `Cnblogs.Architecture.Ddd.Infrastructure.EntityFramework` | EF Core 版 `BaseRepository`（含领域事件派发） |
| `Cnblogs.Architecture.Ddd.Infrastructure.CacheProviders.Redis` | 基于 StackExchange.Redis 的混合缓存 L2 |
| `Cnblogs.Architecture.Ddd.Infrastructure.RedLock` | 基于 RedLock.net 的分布式锁 |
| `Cnblogs.Architecture.Ddd.Infrastructure.FileProviders.AliyunOss` | 阿里云 OSS 文件提供器 |
| `Cnblogs.Architecture.Ddd.Infrastructure.Dapper` / `.Dapper.Clickhouse` | Dapper 上下文抽象与 ClickHouse 模型映射 |
| `Cnblogs.Architecture.Ddd.Infrastructure.MongoDb` | MongoDB 上下文与仓储 |
| `Cnblogs.Architecture.Ddd.Cqrs.Abstractions` | 命令/查询接口、管道行为（校验/缓存/锁/Enricher）、`CommandResponse`、`IBackgroundWorker` |
| `Cnblogs.Architecture.Ddd.Cqrs.DependencyInjection` | `AddCqrs()` 及一系列链式注册扩展 |
| `Cnblogs.Architecture.Ddd.Cqrs.EntityFramework` | EF 版分页与游标分页查询处理器基类 |
| `Cnblogs.Architecture.Ddd.Cqrs.Dapper` / `.Dapper.Clickhouse` / `.Dapper.SqlServer` | Dapper 上下文注册扩展 |
| `Cnblogs.Architecture.Ddd.Cqrs.MongoDb` / `.MongoDb.Analyzer` | Mongo 上下文注册、Mongo 版分页与游标分页查询处理器基类、Mongo LINQ 分析器 |
| `Cnblogs.Architecture.Ddd.Cqrs.AspNetCore` | Minimal API 端点映射、错误响应约定、API 版本、后台队列默认实现 |
| `Cnblogs.Architecture.Ddd.Cqrs.ServiceAgent` | 强类型 HTTP 客户端基类 |
| `Cnblogs.Architecture.ServiceAgent.Design` | dotnet-cnb 生成 ServiceAgent 所需的设计时导出器 |
| `Cnblogs.Architecture.Ddd.EventBus.Abstractions` / `.Dapr` | 集成事件、内存缓冲、Dapr pub/sub |
| `Cnblogs.Architecture.Ddd.Cqrs.AgentFramework` | 将命令/查询暴露为 AI 工具（Microsoft Agent Framework） |

## 解决方案分层布局

设计上将服务分为四层，从内到外分别是 Domain、Infrastructure、Application 和 API/Web/ServiceAgent，外层依赖内层，内层不依赖外层。

一个典型服务的项目布局如下：

```
src/
  MyApp.Domain.ValueObjects/     # 纯枚举（继承 Enumeration），被 Domain/Dto/Payloads 共享
  MyApp.Domain/                  # 实体、领域事件、仓储接口（不含 EF 等基础设施依赖）
  MyApp.Application.Dto/         # 查询返回的 DTO 与错误码（MyAppError : Enumeration）
  MyApp.IntegrationEvents/       # 对外发布的集成事件契约（供消费方 NuGet 引用）
  MyApp.Api.Payloads/            # HTTP 请求 Payload（ServiceAgent 契约的一部分）
  MyApp.Application/             # Command/Query/Handler、领域事件处理器、Enricher
  MyApp.Infrastructure/          # DbContext、EF 配置、仓储实现、迁移
  MyApp.Bootstrapper/            # Api 与 Web 共用的 DI 组装层
  MyApp.Api/                     # Minimal API 主机；Procedure/Composition（Web 层编排）定义在这里
  MyApp.Web/                     # 控制器风格主机（可选，内网后台）
  MyApp.ServiceAgent/            # 由 dotnet-cnb 生成的客户端 NuGet 包
test/
  MyApp.UnitTests/
```

把 ValueObjects、Dto、Payloads、IntegrationEvents 拆成独立项目的目的：让 ServiceAgent 包可以只引用这些轻量契约类型，避免把 Application/Domain 拖进客户端项目。ServiceAgent 的 csproj 通过 `PrivateAssets="all"` 的 ProjectReference + `CopyProjectReferencesToPackage` Target 把这些契约程序集内嵌进 nupkg。

## Domain 层

包：`Cnblogs.Architecture.Ddd.Domain.Abstractions`

### 实体与聚合根

```csharp
public class FakeBlog : Entity<int>, IAggregateRoot
{
    public string Name { get; set; } = string.Empty;
}
```

- `Entity<TKey>`：继承自 `Entity`，带 `TKey Id`。推荐所有新实体都继承它。
- `Entity`：自带 `Deleted`（软删除标记）、`DateAdded`、`DateUpdated`，更新前会自动刷新 `DateUpdated`。仓储的 `DeleteAsync` / `DeleteRangeAsync` 默认软删除（置 `Deleted = true`，传 `softDelete: false` 执行硬删除），查询过滤需要在 EF 配置中自行添加 `HasQueryFilter(x => x.Deleted == false)`。
- `EntityBase`：无默认属性的最小基类，仅用于兼容存量表；新实体不要使用。
- `Entity<TKey>.AddDomainEvent(Func<TKey, IDomainEvent> generator)`：延迟生成领域事件——在实体尚未落库、还没有 Id 时使用，事件在读取 `DomainEvents` 时才用实际 Id 构造。
- `IAggregateRoot`：空标记接口，仓储接口约束聚合根。
- `Enumeration`：智能枚举基类，`Name` + `int Id`，提供 `FromValue<T>()`、`FromDisplayName<T>()`、`GetAll<T>()`。错误码也用它定义。

### 领域事件

```csharp
public record ChildAddedEvent(int ParentId, int ChildId) : DomainEvent;
```

- `DomainEvent` 是 record，自带 `CreateAt` 时间戳；实现 `IDomainEvent`（即 MediatR 的 `INotification`）。
- 聚合内部通过 `AddDomainEvent(...)` 记录事件，仓储保存时自动派发给 `IDomainEventHandler<T>` 处理器。

### 仓储接口

| 接口 | 适用场景 |
| --- | --- |
| `IRepository<TEntity, TKey>` | 基础 CRUD 与批量 API：`GetRangeAsync(keys)` 按主键批量获取，`AddRangeAsync` / `UpdateRangeAsync` / `DeleteRangeAsync` 批量写入；`DeleteAsync` / `DeleteRangeAsync` 默认软删除，传 `softDelete: false` 才执行硬删除；`NoTrackingQueryable` 供 Handler 中的只读查询使用 |
| `INavigationRepository<TEntity, TKey>` | 额外支持带 `includes` 的 `GetAsync(key, includes)` 与 `GetRangeAsync(keys, includes)`（强类型表达式或字符串路径），按需加载导航属性（支持过滤导航属性） |
| `ISqlRepository<TEntity, TKey>` | 额外支持原生 SQL（`SqlQuery` / `ExecuteSqlAsync`） |
| `IUnitOfWork<TEntity, TKey>` | 手动控制提交时机；`Add/Update/Delete` 仅暂存（`Delete` 是硬删除，软删除传 `softDelete: true`），`Attach` 把用 `NoTrackingQueryable` 查出的聚合交给变更跟踪后再修改；`SaveEntitiesAsync()` 在一个事务中提交并派发领域事件，返回更改的行数 |
| `IUnitOfWork` | 提交边界，上面的泛型接口继承它。同一个 DbContext / MongoContext 作用域内所有仓储暂存的更改一起提交，可以把多个聚合放进同一个事务；`DiscardChanges()` 丢弃作用域内所有尚未保存的更改 |

写操作（`AddAsync` / `UpdateAsync` / `DeleteAsync` 等）都会立即提交并派发领域事件；聚合内部多处修改天然落到同一事务的推荐做法是：一次 `GetAsync` 加载聚合（含导航），调用聚合方法完成所有修改，再一次 `UpdateAsync`。

领域事件何时执行处理器，取决于触发保存的方法：

- **即时方法**（`AddAsync` / `UpdateAsync` / `DeleteAsync` 等）：先提交，再派发。处理器里读到的是已提交的数据，适合缓存失效、入队后台任务、发布集成事件这类依赖已提交数据的副作用。处理器里暂存的改动和处理器新产生的事件会在同一次调用内继续保存和派发，不会泄漏到之后的保存。
- **`SaveEntitiesAsync()`**：在一个事务里完成 保存 → 派发 → 处理器的改动由下一轮保存带入 → … → 提交。领域事件处理器与发起更改的命令在同一个事务里执行，处理器抛异常时全部回滚，内存中的暂存更改也会一并丢弃，重试需要重新执行业务逻辑；延迟生成的领域事件（`AddDomainEvent(id => ...)`）此时已经带有数据库分配的主键。处理器在提交前运行，入队后台任务这类依赖已提交数据的副作用不要放在会被 `SaveEntitiesAsync` 触发的处理器里。

两种时机下，处理器里再次调用即时方法都只保存、不提交，事件交给外层统一派发。处理器互相触发事件最多进行 10 轮，超过后抛出 `InvalidOperationException`。

### 提供器

| 接口 | 说明 |
| --- | --- |
| `IDateTimeProvider` | 可替换的时间源，含 `Today()`、`EndOfYesterday()` 等便捷方法；测试时打桩 |
| `IRandomProvider` | 可替换的随机数源 |
| `IIdProvider` | `NextReadable()` 生成人类可读的 `yyyyMMddHHmmssXXXYYY` Id（XXX 为实例位，每实例每秒最多约 100 个）；`NextNumeric()` 生成雪花 Id（epoch 2020-01-01）。用于 `long` 主键或业务单号 |

配套扩展方法 `DateTimeOffsetCalculator.StartOfTheDay/EndOfTheDay/StartOfTheWeek/...` 用于日期计算。

## Infrastructure 层

### EF Core（Cnblogs.Architecture.Ddd.Infrastructure.EntityFramework）

仓储实现只需一行：

```csharp
public class BlogRepository(IMediator mediator, BlogDbContext context)
    : BaseRepository<BlogDbContext, Blog, int>(mediator, context), IBlogRepository;
```

`BaseRepository<TContext, TEntity, TKey>` 的行为要点：

- `GetAsync(key, includes)` 与 `GetRangeAsync(keys, includes)` 支持强类型 Include（可对导航属性使用 `Where` 过滤）和字符串路径（`"Posts.Tags"`）两种形式。
- `AddAsync/UpdateAsync/DeleteAsync` 先 `SaveChangesAsync`，再通过注入的 `IMediator` 派发领域事件；处理器里暂存的改动由随后的保存写入。
- `DeleteAsync` / `DeleteRangeAsync` 默认软删除：把 `Deleted` 置为 `true` 并保存 UPDATE（要求实体继承 `Entity`，否则抛 `InvalidOperationException`；未跟踪的实体会被自动 Attach）。传 `softDelete: false` 才执行 DELETE。两种方式保存后都会解除跟踪，行为一致。
- `UnitOfWork.SaveChangesAsync()` 只提交不派发事件；`SaveEntitiesAsync()` 在一个事务里先保存再派发，处理器的改动由下一轮保存带入，最后提交。调用方已经开启事务时直接加入，不会再次提交；开启了 `EnableRetryOnFailure` 的上下文通过执行策略执行。
- `protected virtual Task BeforeDispatchDomainEventsAsync(IReadOnlyList<IDomainEvent>)` 是派发前的钩子，可用于事件持久化（outbox）或日志；钩子里写入 `Context` 的内容会在下一轮保存时与处理器的改动一起提交。
- `UnitOfWork.DiscardChanges()`：新增的实体解除跟踪，被修改和待删除的实体恢复为修改前的状态，领域事件一并清除；不会回滚已提交的数据，也不会回滚调用方自行开启的事务。
- `QueryableExtensions.AggregateIncludes(...)` 将 Include 列表串成查询。
- `EntityConfigurationExtensions.IgnoreEntityDefaultProperties<T>()`：当实体对应的表没有 `Deleted/DateAdded/DateUpdated` 列时忽略这三个属性。

注意：框架不强制数据库外键，EF 生成的脚本交给 DBA 应用时也会去掉外键约束。

### 缓存（Infrastructure.Abstractions + CacheProviders.Redis）

`ICacheProvider` 是缓存门面，默认实现 `HybridCacheProvider` 建立在 `Microsoft.Extensions.Caching.Hybrid`（HybridCache）之上：

```csharp
Task<TResult> GetOrCreateAsync<TResult>(
    string cacheKey,
    Func<CancellationToken, ValueTask<TResult>> factory,
    TimeSpan? remoteExpires = null,
    TimeSpan? localExpires = null,
    string[]? groupNames = null,
    CancellationToken cancellationToken = default);
```

应用代码一般不直接调用它，而是给查询实现 `ICachableRequest`（见 [Application 层](#application-层cqrs) 与 [How-to：查询缓存](how-to/cache-queries.md)）。

### 分布式锁（Infrastructure.RedLock）

`IDistributedLockProvider.ExecuteWithLockAsync(key, action, expiresIn)`，获取失败抛 `AcquireDistributionLockFailedException`。`AddRedLockDistributionLock(config)` 基于 RedLock.net + Redis。应用代码一般通过 `ILockableRequest` 使用（见下文）。

### 文件（Infrastructure.Abstractions + FileProviders.AliyunOss）

`IFileProvider`（读写删文件流/字节）与 `IFileDeliveryProvider`（生成限时下载链接、设置文件 ACL）。`GetDownloadUrlAsync` 可传入下载时保存的文件名；`SetFileAclAsync` 通过 `FileAcl`（`Default` 继承 Bucket 权限 / `Private` / `PublicRead`）设置访问权限，不支持 ACL 的实现默认抛 `NotSupportedException`。默认实现 `DefaultFileProvider` 直接访问本地文件系统。

`IObjectStorageProvider` 面向对象存储，继承上面两个接口，阿里云 OSS 的实现是 `AliyunOssStorageProvider`（原 `AliyunOssFileProvider` / `AliyunOssFileDeliveryProvider` 已合并进来）。`AddAliyunOssFileProviders(config)` 把三个接口注册到同一个实例，原有注入 `IFileProvider` / `IFileDeliveryProvider` 的代码不需要改动（AccessKeyId 留空时回退到 ECS RAM 角色）。新增能力：

- `SaveFileAsync(filename, stream, SaveFileOptions)`：一次请求写入元数据（`ContentType` / `CacheControl` 等）和 ACL（`Acl`），不需要写完再调 `SetFileAclAsync`；`Acl` 为 `Default` 时不下发，跟随 bucket 权限。返回 `FileHashes`（ETag / `Md5` / `Crc64`），保存后可以直接建索引，不用再读一次元数据。
- `GetPresignedUrlAsync(filename, duration, PresignedUrlOptions)`：预签名访问地址，可覆盖响应头，例如 `ContentDisposition = "inline"` + `CacheControl = "private"` 用于后台预览。
- `GetUploadUrlAsync(filename, duration, SaveFileOptions)`：预签名 PUT 直传地址，文件内容不再经过应用服务器。上传时必须把返回的 `Headers` 一并带上：其中 `x-oss-*`、`Content-Type` 参与签名，`Cache-Control` 不参与签名但对象的元数据靠它写入。bucket 需要配置 CORS 允许 PUT 和这些请求头。
- 分片直传：`InitiateMultipartUploadAsync` 发起并写入元数据 → `GetPartUploadUrlsAsync` 取各分片的预签名地址（分片大小由调用方决定）→ 浏览器上传分片并收集 ETag → `CompleteMultipartUploadAsync` 合并并写入 ACL（对象此时才可见），返回 `FileHashes`（`Md5` 恒为 `null`，分片上传的对象没有整文件的 MD5）；放弃时调 `AbortMultipartUploadAsync` 清理已上传的分片。
- `GetPublicUrl(filename)`：公开读对象的长期地址，按 bucket + endpoint/region 拼接，协议跟随 `UseHttps`。
- `GetUploadUrlAsync(filename, duration, SaveFileOptions, contentMd5)`：多传一个 32 位 hex 的 MD5，它以 `Content-MD5` 头参与签名并出现在返回的 `Headers` 里，OSS 会拒绝内容与它不一致的上传（400 `InvalidDigest`，漏发这个头则是 403）。因此经过这个地址直传的文件，其 MD5 一定是调用方声明的那个，应用服务器不需要读回内容就能按 MD5 建索引。
- `GetFileMetadataAsync(filename)`：不下载内容读取 `FileMetadata`（ETag、大小、`ContentType` 等元数据），文件不存在返回 `null`，可用于确认直传是否落地。`Md5` 是内容 MD5 的小写 hex，只有单次 PutObject 上传（含预签名直传）的文件才有，分片上传的 ETag 是按分片 ETag 拼出来的，不是 MD5，此时为 `null`；`Crc64` 是整个文件的 CRC64-ECMA，分片上传的文件也有，但它是更弱的哈希。
- `ComputeCrc64(stream)`：按存储使用的算法计算内容的 CRC64，返回 `ulong`，用来和 `FileHashes.Crc64` / `FileMetadata.Crc64` 比对，例如浏览器分片直传完成后，拿客户端算出的 CRC64 和 `CompleteMultipartUploadAsync` 返回的值比对。从流的当前位置读到末尾，不关闭流。阿里云用的是 **CRC-64/XZ**：ECMA-182 多项式的反射形式（`0x42F0E1EBA9EA3693` 反射为 `0xC96C5795D7870F42`），init 和 xorout 都是全 1，`"123456789"` 的校验值是 `0x995DC9BBDF1939FA`，浏览器端选 CRC 库时拿这个值自检即可。浏览器端自己实现时注意结果是 64 位无符号数，要用 BigInt 或字符串处理。
- `CopyFileAsync(source, destination, options, sourceETag)`：在存储内部复制文件，内容不经过应用服务器，返回新文件的 ETag。不传 `options` 时元数据和 ACL 原样复制；传了则用 `options` 替换元数据和 ACL（`ContentType` 留空沿用源文件的），语义与 `SaveFileAsync` 一致。传入读到的 `sourceETag` 可断言源文件没被覆盖或删除，不成立时返回 `null` 且不复制（404 / 412），而不是把一个过期的索引条目复制成错误的文件。

这几项组合起来可以在应用层实现秒传：客户端先算好文件的 MD5 → 应用查自己的哈希索引 → 命中则 `CopyFileAsync` 复制已有文件（带上索引里记录的 ETag），未命中则用 `GetUploadUrlAsync(..., contentMd5)` 签一个带 MD5 校验的直传地址。文件由应用服务器写入时（`SaveFileAsync` / 分片合并），`FileHashes` 随写入结果直接返回；预签名直传的内容不经过应用服务器，上传完成后用 `GetFileMetadataAsync` 确认落地并读回 ETag，连同声明的 MD5 一起记入索引。注意索引命中等于"把一个已有文件交给当前用户"，**索引必须按用户（或租户）隔离，或只允许公开读的文件参与秒传**，否则知道某个文件 MD5 的人就能拿到别人的私有文件；这个授权判断在应用层，provider 只提供上述不带策略的原语。

### Dapper 与 ClickHouse

当查询超出 EF 的表达范围（重报表、跨库、超大 IN 列表）时可以走 Dapper 逃生舱：

```csharp
services.AddDapperContext<AnalyticsDapperContext>()
    .UseSqlServer(connectionString);          // 或 .UseClickhouse(connectionString)
```

继承 `DapperContext`，注入后 `CreateDbConnection()` 即可用原生 Dapper。ClickHouse 场景继承 `ClickhouseDapperContext`，用 `ConfigureModels` 声明实体到表的映射后，`BulkWriteAsync<T>()` 可批量写入。

### MongoDB

`AddMongoContext<TContext>(connectionString, databaseName)` 注册 Mongo 上下文与 `MongoBaseRepository`（与 EF 仓储同构，含领域事件与事务性批量写）。安装 `Cnblogs.Architecture.Ddd.Cqrs.MongoDb.Analyzer` 可获得预配置为 LINQ3 的 Mongo LINQ 分析器。

### 分页与排序模型（Infrastructure.Abstractions）

- `PagedList<T>`：`Items` + `PageIndex` + `PageSize` + `TotalCount`，是分页查询的标准返回类型。
- `CursorPagedList<T>`：`Items` + `NextCursor` + `HasNext` + `PrevCursor` + `HasPrev` + `TotalCount`（总数未知时为 `null`），是游标分页查询的标准返回类型，`HasNext`/`HasPrev` 为 `false` 表示没有下一页/上一页。
- `PagingParams(PageIndex, PageSize)`：Minimal API 中自动从路由或查询字符串绑定 `pageIndex`/`pageSize`。
- 游标分页的 `Limit`/`Cursor` 是查询上的普通属性（查询字符串 `limit`/`cursor`），Minimal API 和 MVC 控制器原生绑定，不需要专门的参数类型。
- `CursorEncoding`：游标的编码方式。`Plain`（默认）游标就是单个键的值，只支持一个游标键；`Base64` 支持复合键，内容对外不可见。
- `CursorEncoder`：游标键的值与游标字符串之间的编解码，上一页的游标带 `-` 前缀。
- `OrderBySegmentConfig.RegisterSortableProperty<TSource, TProperty>(name, lambda)`：注册排序白名单；`OrderByString`（如 `"-dateAdded,id"`）解析时忽略未注册的名字。
- `System.Linq.QueryOrderer` / `QueryPager`：`IQueryable` 的排序与分页扩展，`Paging()` 是偏移分页，`AfterCursor()`/`BeforeCursor()` 是键集分页（向后/向前）。

## Application 层（CQRS）

包：`Cnblogs.Architecture.Ddd.Cqrs.Abstractions`

### 请求类型

| 接口 | 返回 | 用途 |
| --- | --- | --- |
| `ICommand<TError>` | `CommandResponse<TError>` | 无返回体的命令 |
| `ICommand<TView, TError>` | `CommandResponse<TView, TError>` | 有返回体的命令 |
| `IQuery<TView>` | `TView?`（找不到为 null → HTTP 404） | 单项查询 |
| `IListQuery<TList>` | `TList` | 小型不分页列表（如省市、地址） |
| `IOrderedQuery<TList>` | `TList` + `OrderByString` | 支持排序的列表 |
| `IPageableQuery<TElement>` | `PagedList<TElement>` | 分页列表 |
| `IPageableModelQuery<TModel>` | `PagedList<TModel>` | 同上，DTO 实现 `IModel` 标记接口，配合 `EfPageableModelQueryHandler` 与 Enricher 使用 |
| `ICursorPagedQuery<TElement>` | `CursorPagedList<TElement>` | 游标分页列表，排序由 Handler 的游标键固定 |
| `ICursorPagedModelQuery<TModel>` | `CursorPagedList<TModel>` | 同上，DTO 实现 `IModel` 标记接口，配合 `EfCursorPagedModelQueryHandler` 与 Enricher 使用 |

`ICommand` 自带 `bool ValidateOnly` 干跑标志。`TError` 是 `Enumeration` 子类，集中定义该聚合的业务错误码。

Command/Query 的 Handler 之间不互相 `Send`。一个用例需要多个 Command/Query 时，它属于编排层（`IOrchestration`），放在 Web 层的 [Procedure 与 Composition](#编排procedure-与-composition) 里，而不是嵌套调用。

### CommandResponse 与错误码

```csharp
public class InvoiceError : Enumeration
{
    public static readonly InvoiceError ItemAlreadyInvoiced = new(1, "商品已在其他发票中");
    public static readonly InvoiceError InvalidStatus = new(2, "发票状态不正确");

    [method: JsonConstructor]
    private InvoiceError(int id, string name) : base(id, name) { }
}
```

`CommandResponse` 家族（`CommandResponse` / `CommandResponse<TError>` / `CommandResponse<TView, TError>`）提供 `Success()` / `Success(view)` / `Fail(errorCode)` 静态工厂；`IsSuccess()` 判断成败；`ErrorCode` 携带错误码。HTTP 侧自动翻译为 200/204/400/429（见 [API 层](#api-层)）。

### 管道行为

`AddCqrs()` 默认注册 `ValidationBehavior` 与 `LoggingBehavior`，其他行为按需追加：

| 行为 | 触发条件 | 效果 |
| --- | --- | --- |
| `ValidationBehavior` | 请求实现 `IValidatable` | 调用 `Validate(ValidationErrors)`，有错误则 Handler 不执行：响应是 `IValidationResponse`（命令、Procedure）时把错误放进响应（HTTP 400），否则抛 `RequestValidationException`（HTTP 400，MCP 工具 `isError: true`） |
| `LoggingBehavior` | 所有请求 | Debug 级记录请求进入/完成 |
| `CacheableRequestBehavior` | 请求实现 `ICachableRequest`（需 `AddHybridQueryCache()`） | 按 `CacheKey()` 走 HybridCache；本地/远端行为与过期时间由请求自己声明 |
| `LockableRequestBehavior` | 请求实现 `ILockableRequest`（需注册锁提供器） | 分布式锁包裹 Handler；抢锁失败返回 `IsConcurrentError = true`（HTTP 429） |
| `EnricherBehavior` | 请求实现 `IEnrichableRequest`（即所有 Query/ICommand<TView,TError>，需 `AddEnrichers()`） | Handler 返回后对结果逐个/批量调用匹配的 `IEnricher<T>` 补全外部数据 |

### 校验：IValidatable

静态格式校验（无需查库）放在命令上，框架自动执行并返回 400：

```csharp
public record AddEntityCommand(string Name, bool ValidateOnly = false)
    : ICommand<EntityError>, IValidatable
{
    public void Validate(ValidationErrors errors)
    {
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add(new ValidationError("分类名称不能是空的", nameof(Name)));
    }
}
```

需要查库的逻辑校验放在 Handler 里，失败返回 `CommandResponse.Fail(errorCode)`。

`IValidatable` 不限于命令。Query、Composition 的响应不是 `CommandResponse`，装不下校验错误，所以校验失败时管道抛出 `RequestValidationException`：`MapQuery`/`MapComposition` 把它映射为 400（与命令的校验失败同一套错误形态），MCP 工具返回 `isError: true`。继承 `ApiControllerBase` 的控制器由它的异常过滤器映射为 400，其它进程内直接 `Send` 的调用方需要自己处理这个异常。校验在管道最外层执行、先于缓存，失败的请求不会写入缓存。按约定查询不实现 `IValidatable`（见“查询不报错”），需要把非法参数明确报给调用方时（例如 MCP 工具要让模型知道哪个参数错了）才用它。

### 缓存：ICachableRequest

查询实现 `ICachableRequest` 后自动走缓存：

- `LocalCacheBehavior` / `RemoteCacheBehavior`（`UpdateCacheIfMiss` 或 `DisabledCache`）
- `LocalExpires`（秒级，如 15s）/ `RemoteExpires`（分钟级以上）
- `CacheGroupKey()` / `CacheGroupKeys()`：缓存分组；`GetCacheKeyParameters()`：缓存键组成，默认以 `-` 连接小写化。
- 失效：`InvalidCacheRequest(request[, InvalidWholeGroup])` 精确/整组失效；`InvalidCacheGroupsRequest(groupKeys)` 按组名失效（注意类型名是复数 Groups）。通常在领域事件处理器中发送。

### 锁：ILockableRequest

命令实现 `GetLockKey()`（可选 `IConfigurableLockableRequest.ExpiresIn` 指定过期），配合 `AddDistributionLock<TProvider>()`（或 `AddRedLockDistributionLock(config)`）即可防并发重复执行，失败自动映射 429。

### Enricher

查询结果需要聚合外的数据（另一个服务、另一个数据库）时，定义 `IEnricher<T>`：

```csharp
public class OrderEnricher(IOrderingClient client) : IEnricher<OrderDto>
{
    public bool AllowParallel => true;   // HTTP 调用可并行；EF 查询必须 false
    public async Task EnrichAsync(OrderDto model, CancellationToken ct) { /* 单个补全 */ }
    public async Task BulkEnrichAsync(IEnumerable<OrderDto> models, CancellationToken ct)
    {
        // 收集 Id → 一次批量调用 → 字典回填，避免 N+1
    }
}
```

详见 [How-to：Enricher](how-to/enrich-query-results.md)。

### 分页查询基类

EF 分页查询继承 `EfPageableQueryHandler<TQuery, TEntity, TView>`（Model 变体为 `EfPageableModelQueryHandler`），只需实现 `Filter(query)` 与 `DefaultOrderBy(query, queryable)`。基类负责：解析 `OrderByString`、`CountAsync`、`Paging()`、Mapster `ProjectToType<TView>()`、`ToListAsync()`。两个内建技巧：

- `PageSize = 0`：只查 `TotalCount` 不取数据——统计数量不需要单独的查询。
- 负数 `PageIndex`：按默认排序的相反方向取页（配合 `DefaultReverseOrderBy` 虚方法）。

### 游标分页查询基类

深翻页或数据频繁增删的列表（信息流、无限滚动）用游标分页，不会像偏移分页那样重复或漏项。继承 `EfCursorPagedQueryHandler<TQuery, TEntity, TView>`（Model 变体为 `EfCursorPagedModelQueryHandler`），只需实现 `Filter(query)` 并声明 `CursorKeys`：

```csharp
protected override IReadOnlyList<OrderBySegment> CursorKeys { get; } =
[
    OrderBySegment.Create<PostDto, DateTimeOffset>(isDesc: true, x => x.DateAdded),
    OrderBySegment.Create<PostDto, int>(isDesc: true, x => x.Id),
];

// 复合键需要 Base64 编码
protected override CursorEncoding CursorEncoding => CursorEncoding.Base64;
```

基类负责：按游标键排序、`CountAsync`、键集过滤（`QueryPager.AfterCursor`/`BeforeCursor`，多取一条判断是否还有下一页/上一页）、Mapster `ProjectToType<TView>()`、`ToListAsync()`。要点：

- 游标键是 `TView` 上的属性，并且 `TEntity` 上要有同名同类型的属性，这样排序和过滤发生在投影之前；最后一个键必须能唯一确定一条记录（通常是 Id）。
- 默认 `CursorEncoding.Plain`：只支持一个游标键，游标就是值本身（`?limit=20&cursor=12345`）；多个键时覆写为 `CursorEncoding.Base64`。
- 回传 `nextCursor` 取下一页，回传 `prevCursor`（带 `-` 前缀）取上一页，两者用同一个 `cursor` 参数。
- 游标无效（无法解析，或 `Base64` 模式下游标键已变化）时忽略，从第一页开始。
- `Limit = 0` 同样只查 `TotalCount`。

详见 [How-to：实现查询](how-to/implement-query.md)。

## DI 组装

`AddCqrs(params Assembly[])` 扫描程序集注册 MediatR 处理器，返回 `CqrsInjector` 支持链式追加：

```csharp
builder.Services.AddCqrs(typeof(GetArticleQuery).Assembly, typeof(CreateArticleCommand).Assembly)
    .AddLongToStringJsonConverter()
    .AddDefaultIdProvider(0)
    .AddEventBus(o => o.UseDapr("myapp"))
    .AddHybridQueryCache()
    .AddEnrichers()
    .AddBackgroundWorker()
    .AddRedLockDistributionLock(builder.Configuration)
    .AddDefaultDateTimeAndRandomProvider();
```

| 扩展方法 | 作用 |
| --- | --- |
| `AddDefaultDateTimeAndRandomProvider()` / `AddDateTimeProvider<T>()` / `AddRandomProvider<T>()` | 注册时间/随机数提供器 |
| `AddDefaultIdProvider([instanceId])` / `AddIdProvider<T>()` | 注册 Id 提供器 |
| `AddHybridQueryCache()` | 启用查询缓存管道 + `InvalidCacheRequest` 处理器 + HybridCache（L1 内存；注册了 `IDistributedCache` 实现时自动作为 L2） |
| `AddRedisQueryCache(connectionStringOrConfig)` | 注册 StackExchange.Redis 分布式缓存并启用混合查询缓存（L1 + L2 一步到位） |
| `AddEnrichers()` | 扫描注册 `IEnricher<T>` 与 Enricher 管道 |
| `AddDistributionLock<T>()` / `AddRedLockDistributionLock(config)` | 启用分布式锁管道 |
| `AddDefaultFileProvider()` / `AddFileProvider<T>()` / `AddFileDeliveryProvider<T>()` / `AddObjectStorageProvider<T>()` | 文件提供器 |
| `AddEventBus(o => ...)` | 集成事件总线（见下文） |
| `AddBackgroundWorker()` | 后台队列：排队执行请求，按去重键合并重复的请求，可按键查询状态和取消（见下文） |
| `AddAgentFramework()` | AI 工具集成（见下文） |
| `UseProblemDetails()` / `UseCustomCommandErrorResponseMapper(...)` | 命令错误响应格式 |
| `AddLongToStringJsonConverter()` | `long` 序列化为 JSON 字符串（避免前端精度丢失） |

另外团队的 `Cnblogs.Redis` 包（`AddCnblogsRedis(config, section)`）用于注册命名 Redis 连接供业务直接使用，与框架缓存互不冲突。

## API 层

包：`Cnblogs.Architecture.Ddd.Cqrs.AspNetCore`

### Minimal API 映射

```csharp
var apis = app.NewVersionedApi();
var v1 = apis.MapGroup("/api/v{version:apiVersion}").HasApiVersion(1);

v1.MapQuery<ListStringsQuery>("strings");                                  // GET，分页参数自动绑定
v1.MapQuery<GetStringQuery>("apps/{appId}/strings/{stringId:int}/value");  // GET，404 语义自动处理
v1.MapCommand("articles", ([FromBody] CreateArticlePayload payload)
    => new CreateArticleCommand(payload.Title));                           // 动词由命令名推断
v1.MapPutCommand<IssueInvoiceCommand>("invoices/{invoiceId:long}:issue");  // 显式指定动词
v1.MapDeleteCommand<RemoveNoteCommand>("corporations/{corpId:int}/notes/{id:int}");
v1.MapPostProcedure("invoices/{invoiceId:long}:close",
    (long invoiceId, [FromBody] CloseInvoicePayload payload) => new CloseInvoiceProcedure(invoiceId, payload.Reason));
v1.MapComposition<PostDetailComposition>("posts/{postId:long}/detail");  // 只读编排，GET
```

- `MapQuery<T>(route)`：`T` 经 `[AsParameters]` 从路由/查询字符串构造；返回 null 自动 404。`MapNullableRouteParameter.Enable` 会为可空路由参数生成 `-` 占位的路由变体（如 `apps/-/instance/-/roles`）；`enableHead: true` 额外生成 HEAD 端点。
- `MapCommand<TCommand>(route)`：按命令类型名前缀推断 HTTP 动词——`Create/Add/New` → POST，`Update/Modify/Replace/Alter` → PUT，`Delete/Remove/Clean/Clear/Purge` → DELETE，其余 PUT。可用 `MapPrefixToPost(...)` 等扩展调整前缀表。
- `MapPostCommand` / `MapPutCommand` / `MapDeleteCommand`：显式指定动词的形式，命令从路由/查询绑定；带请求体的场景用 Delegate 形式从 `[FromBody]` Payload 构造命令。
- `MapPostProcedure` / `MapPutProcedure` / `MapProcedure(route, handler, method)`：映射 `IProcedure`，HTTP 方法显式指定（非幂等 POST，幂等 PUT），不按名字前缀推断。
- `MapComposition<T>(route)`：映射 `IComposition<TView>`，用法与 `MapQuery<T>` 相同。
- 路由风格遵循 Google Cloud AIP：资源复数小写连字符（`entity-groups`）、自定义动词 camelCase 后缀（`:batchGet`、`:search`）、不适用时用 `-` 占位。

### 编排：Procedure 与 Composition

包：`Cnblogs.Architecture.Ddd.Cqrs.AspNetCore`（基接口 `IOrchestration` 在 `Cnblogs.Architecture.Ddd.Cqrs.Abstractions`）

| 接口 | 返回 | 用途 |
| --- | --- | --- |
| `IProcedure` | `ProcedureResponse` | 顺序执行多个 Command，无返回体 |
| `IProcedure<TView>` | `ProcedureResponse<TView>` | 顺序执行多个 Command/Query，全部成功时返回 `TView` |
| `IComposition<TView>` | `TView?`（null → HTTP 404） | 把多个 Query 组合成一个返回值 |
| `ICursorPagedComposition<TElement>` | `CursorPagedList<TElement>` | 把已有的 `IPageableQuery` 包装成游标分页，取数后可用外部服务过滤 |

它们的 Handler 可以注入 `ISender`，Command/Query 的 Handler 不可以。Procedure 不是事务，每个 Command 各自提交，需要原子的步骤应合并成一个 Command；某个步骤失败时，该步骤的 `CommandResponse` 原样映射为 HTTP 响应。

游标分页的组合有现成基类 `CursorPagedCompositionHandlerBase<TComposition, TQuery, TElement>`：继承后实现 `CreatePageQuery` 返回已有的分页查询，需要过滤时覆写 `FilterAsync`；`TotalCount` 默认是底层查询的总数，可以覆写 `GetTotalCountAsync` 返回 `null`（未知）或其他值。游标是底层查询已被消费的条数，回传 `prevCursor`（负数）时从该位置逐页向前扫描。

`ICqrsAgent` 也实现了 `IOrchestration`：Agent 自己就是编排器，所以 Procedure/Composition 不会暴露成 Agent 的工具，但可以用 `MapMcpTool<T>` 暴露成 MCP 工具。工具调用失败时（命令失败、Procedure 的步骤失败、校验失败）返回 `isError: true`，`content` 里是描述错误的 JSON；查不到仍是普通结果。

详见 [How-to：编排命令与查询](how-to/orchestrate-commands.md)。

### 响应与错误约定

| 情况 | 结果 |
| --- | --- |
| 命令成功且无返回体 | 204 No Content |
| 命令成功且有返回体（`IObjectResponse`） | 200 + 返回体 JSON |
| `IValidatable` 校验失败 | 400（默认纯文本，`UseProblemDetails()` 换 ProblemDetails） |
| Handler 返回 `Fail(errorCode)` | 400 + 错误信息 |
| 分布式锁冲突（`IsConcurrentError`） | 429 |

客户端发送 `Accept: application/cqrs`（或 `X-Cqrs-Version: 2`）时，命令响应改用完整的 `CommandResponse` JSON 信封（含 `ErrorCode` 等字段），ServiceAgent 默认使用该协议。`CqrsHttpOptions` 支持自定义错误映射。

### 版本与其他

- `AddCnblogsApiVersioning()`：注册 API 版本（URL 段 `{version:apiVersion}` + 按命名空间约定 + OpenApi Explorer）。
- 控制器风格：`[ApiController]` 继承 `ApiControllerBase`，用 `HandleCommandResponse(response)` 得到与 Minimal API 一致的语义；`AddControllers().AddCqrsModelBinderProvider()` 让控制器也能绑定 `PagingParams`。内网管理后台可以用这种风格。
- `[Trimmed]` 特性：JSON 反序列化时自动去除字符串首尾空白。

## ServiceAgent

消费方通过生成的强类型客户端调用上述 API，无需手写 HttpClient。

服务端（API 项目）：

1. 引用 `Cnblogs.Architecture.ServiceAgent.Design`（仅生成时生效，运行时是 no-op）。
2. 安装全局工具 `dotnet tool install -g dotnet-cnb`。
3. 执行生成（多数项目根目录有 `generate-service-agent.ps1`）：

```bash
dotnet cnb serviceagent generate \
  --api-project ./src/MyApp.Api \
  --output ./src/MyApp.ServiceAgent \
  --namespace MyApp.ServiceAgent \
  --base-url http://myapp-api \
  --clean
```

生成原理与 EF 设计时工具一致：Design 包通过 HostingStartup 在应用启动时把真实端点导出为 manifest，工具再生成代码。产物三个文件：`IMyAppService.cs`（每个端点一个强类型方法，分页方法带 `pageIndex/pageSize/orderByString` 参数）、`MyAppService.cs`（继承 `CqrsServiceAgent<MyAppError>`）、`ServiceAgentExtensions.cs`（`AddMyAppService()`）。多版本 API 默认生成 `IMyAppV1Service`/`IMyAppV2Service`，`--api-version N` 可只生成指定版本。`MapPostProcedure`/`MapPutProcedure`/`MapComposition` 注册的端点同样参与生成：Procedure 的方法名去掉 `Procedure` 后缀，返回 `CommandResponse<TView?, TError>`；Composition 像查询一样生成。

消费方：

```csharp
services.AddServiceAgent<IMyAppService, MyAppService>("http://myapp-api");
```

`AddServiceAgent` 注册 Typed HttpClient，自动附加 `Accept: application/cqrs`、`X-Cqrs-Version: 2` 头，配置标准 resilience（安全方法重试最多 3 次）与可选日志。基类 `CqrsServiceAgent<TError>` 提供 `GetItemAsync` / `HasItemAsync` / `ListItemsAsync` / `ListPagedItemsAsync` / `BatchGetItemsAsync` / `Post/Put/DeleteCommandAsync`，自动处理 204/200/cqrs 信封三种响应协议。

## 后台队列（IBackgroundWorker）

包：`Cnblogs.Architecture.Ddd.Cqrs.Abstractions`（接口）+ `Cnblogs.Architecture.Ddd.Cqrs.AspNetCore`（默认实现）

```csharp
// Program.cs
builder.Services.AddCqrs(typeof(CatalogCategoryCleanupHandler).Assembly)
    .AddBackgroundWorker();

// 领域事件处理器：只负责入队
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

- 入队：`EnqueueAsync(request, deduplicationKey)` 返回 `BackgroundJobEnqueueResult`（去重键 + 是否入队）。`request` 是普通的 CQRS 请求（通常是命令），不需要实现额外的接口。
- 去重键：队列中已有带着相同键的任务在等待时，本次不入队（`Enqueued` 为 `false`）。键需要在队列内唯一，建议带上业务前缀；不传时自动生成一个 GUID 并随结果返回。
- 查询：`GetJob(key)` 返回 `BackgroundJobInfo`（状态、请求、入队/开始/结束时间、失败原因），状态为 `Waiting` → `Running` → `Succeeded` / `Failed` / `Cancelled`。任务结束后默认保留 5 分钟供查询。
- 取消：`TryCancel(key)` 尽可能取消。等待中的任务不再执行；执行中的任务收到取消信号，是否停下来取决于处理器是否响应 `CancellationToken`。
- 执行：严格依次，顺序与入队顺序一致；每个请求一个新的 DI 作用域，经 `IMediator.Send` 走与 HTTP 相同的管道。响应被丢弃，失败的 `CommandResponse` 记 Warning，处理器抛异常记 Error 并继续执行下一个。
- 容量：队列最多等待 1000 个请求（`AddBackgroundWorker(o => o.Capacity = ...)`），满了以后入队会等待空位，不会丢请求或抛异常。
- 限制：队列在进程内，不持久化，进程重启时未执行的请求丢失；多实例部署时各实例独立，去重、查询和取消都只在实例内生效。需要跨实例互斥时，让该命令同时实现 `ILockableRequest`。

详见 [How-to：把请求放到后台执行](how-to/run-background-jobs.md)。

## 集成事件（EventBus）

包：`Cnblogs.Architecture.Ddd.EventBus.Abstractions`（+ `.Dapr`）

```csharp
// 契约（MyApp.IntegrationEvents 项目）
[assembly: AssemblyAppName("myapp")]   // Dapr pub/sub 的 app 名，决定 topic 前缀

public record InvoiceIssuedIntegrationEvent(Guid Id, DateTimeOffset CreatedTime, long InvoiceId)
    : IntegrationEvent(Id, CreatedTime);
```

- 发布：领域事件处理器中注入 `IEventBus`，调用 `PublishAsync` / `TryPublishAsync`（后者吞掉并记录失败，不中断业务）。
- 事件先进进程内 `InMemoryEventBuffer`（上限防泄漏），`PublishIntegrationEventHostedService` 每秒批量经 Dapr pub/sub 发布到 topic `{appName}.{eventName}`；连续失败 5 次自动降级为每 60 秒重试，成功后恢复。
- 订阅：`app.Subscribe<OrderPaidIntegrationEvent>()`（或按程序集/处理器批量订阅），自动注册 `/subscriptions/{appName}/events/{eventName}` 端点；处理器实现 `IIntegrationEventHandler<TEvent>`，内部照常 `IMediator.Send` 命令。

详见 [How-to：集成事件](how-to/publish-integration-events.md)。

## AgentFramework（AI 工具集成）

包：`Cnblogs.Architecture.Ddd.Cqrs.AgentFramework`（基于 Microsoft.Extensions.AI + Microsoft.Agents.AI）

```csharp
builder.Services.AddCqrs(typeof(CreateArticleCommand).Assembly)
    .AddAgentFramework(o => o.Discovery = ToolDiscovery.Marked);

[AgentTool(Description = "Create an article with the given title.")]
public record CreateArticleCommand(string Title, bool ValidateOnly = false)
    : ICommand<ArticleError>;

public class ArticlesAgent : ICqrsAgent
{
    public string Name => "articles-agent";
    public string Instructions => "You manage articles.";
    public IReadOnlyList<Type>? AllowedRequestTypes => [typeof(CreateArticleCommand)];
}

app.MapAgent<ArticlesAgent>("/agents/articles");   // POST { "prompt": "..." }
```

标记了 `[AgentTool]` 的命令/查询会生成为 `AIFunction` 工具，AI 调用时走与 HTTP 相同的 MediatR 管道（校验/缓存/锁/Enricher照常生效）。`CqrsAgentOptions` 默认隐藏 `ValidateOnly`/`PagingParams` 等基础设施参数、分页上限 20 条；分页查询展平为 `pageIndex`/`pageSize`，游标分页查询的 `cursor`/`limit` 直接出现在工具参数里（`limit` 可选，不传时取分页上限，页大小由服务端决定），模型根据结果里的 `hasNext`/`hasPrev` 判断是否继续，并把上一次结果的 `nextCursor`/`prevCursor` 回传给 `cursor` 即可翻页；`AllowValidateOnly = true` 可把干跑参数暴露给模型。

`ICqrsAgent` 实现了 `IOrchestration`：Agent 本身就是编排器，通过调用工具来编排命令与查询，因此只有 Command/Query 会暴露为它的工具。

## 任务导航

| 任务 | 文档 |
| --- | --- |
| 定义聚合根、子实体与领域事件 | [define-aggregate](how-to/define-aggregate.md) |
| 实现一个命令（校验、ValidateOnly、错误码、锁） | [implement-command](how-to/implement-command.md) |
| 实现查询（三件套、分页、排序、Mapster） | [implement-query](how-to/implement-query.md) |
| 编排多个命令/查询（Procedure、Composition） | [orchestrate-commands](how-to/orchestrate-commands.md) |
| 暴露 HTTP API（路由风格、版本、错误响应） | [expose-api](how-to/expose-api.md) |
| 生成与使用 ServiceAgent | [setup-service-agent](how-to/setup-service-agent.md) |
| 给查询加缓存与失效 | [cache-queries](how-to/cache-queries.md) |
| 把请求放到后台执行（去重、状态查询、取消） | [run-background-jobs](how-to/run-background-jobs.md) |
| 用 Enricher 聚合外部数据 | [enrich-query-results](how-to/enrich-query-results.md) |
| 发布/订阅集成事件 | [publish-integration-events](how-to/publish-integration-events.md) |

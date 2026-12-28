# How-to：编排命令与查询（Procedure 与 Composition）

**场景**：一个用例需要顺序执行多个 Command，或者把多个 Query 组合成一个返回值。Command/Query 的 Handler 之间不允许互相 `Send`，这类编排属于 Web 层，用 `IProcedure` 和 `IComposition` 表达。

## 1. 层级

```
入口：HTTP 端点 / MCP 工具 / 事件订阅
  │
编排层（IOrchestration）：Procedure、Composition、领域事件处理器、AI Agent   ← 可以 Send Command/Query
  │
叶子：Command / Query（一个 CommandHandler 就是一个事务）
```

`IOrchestration` 是 `Cnblogs.Architecture.Ddd.Cqrs.Abstractions` 里的标记接口，标明“位于 Command/Query 之上，可以编排它们”。`IProcedure` / `IComposition` 定义在 `Cnblogs.Architecture.Ddd.Cqrs.AspNetCore` 包里，Application 层不引用这个包，所以 Command/Query 在编译期就调不到它们。

规则归结为三条：

1. `ICommandHandler` / `IQueryHandler` 的实现不注入 `ISender`。
2. `IOrchestration` 的实现（Procedure、Composition）、事件处理器、MCP 工具可以 `Send` Command/Query。
3. 编排类型之间不互相调用。

“想在 Handler 里 `Send` 另一个请求”的背后通常是三种不同的动机，归宿各不相同：

| 动机 | 归宿 |
| --- | --- |
| 复用一段校验或查询条件 | 下沉：聚合方法、领域服务、仓储或扩展方法 |
| 多步流程 | 上移：Procedure（写）/ Composition（读） |
| 事后反应（清缓存、发通知） | 领域事件 + `IDomainEventHandler` |

## 2. Procedure：Web 层的 Command 替代

```csharp
// MyApp.Api/Procedures/CloseInvoiceProcedure.cs
public record CloseInvoiceProcedure(long InvoiceId, string? Reason, bool ValidateOnly = false)
    : IProcedure<InvoiceDto>;

// MyApp.Api/Procedures/CloseInvoiceProcedureHandler.cs
public sealed class CloseInvoiceProcedureHandler(ISender sender)
    : IProcedureHandler<CloseInvoiceProcedure, InvoiceDto>
{
    /// <inheritdoc />
    public async Task<ProcedureResponse<InvoiceDto>> Handle(
        CloseInvoiceProcedure request,
        CancellationToken cancellationToken)
    {
        var closed = await sender.Send(
            new CloseInvoiceCommand(request.InvoiceId, request.ValidateOnly),
            cancellationToken);
        if (closed.IsSuccess() == false)
        {
            return ProcedureResponse<InvoiceDto>.Fail(closed, nameof(CloseInvoiceCommand));
        }

        var notified = await sender.Send(
            new SendInvoiceClosedNoticeCommand(request.InvoiceId, request.ValidateOnly),
            cancellationToken);
        if (notified.IsSuccess() == false)
        {
            return ProcedureResponse<InvoiceDto>.Fail(notified, nameof(SendInvoiceClosedNoticeCommand));
        }

        if (request.ValidateOnly)
        {
            return ProcedureResponse<InvoiceDto>.Success();
        }

        var invoice = await sender.Send(new GetInvoiceQuery(request.InvoiceId), cancellationToken);
        return ProcedureResponse<InvoiceDto>.Success(invoice);
    }
}
```

- `IProcedure` 没有返回体，响应是 `ProcedureResponse`，全部步骤成功时返回 `ProcedureResponse.Success()`；`IProcedure<TView>` 的响应是 `ProcedureResponse<TView>`，成功时返回 `ProcedureResponse<TView>.Success(view)`（不需要返回值时用无参的 `Success()`）。
- 注入 `ISender` 而不是 `IMediator`，编排只需要 `Send`。
- 步骤失败时用 `ProcedureResponse.Fail(步骤的响应, 步骤名)` 返回，HTTP 响应与直接调用该命令失败时完全一致：400 校验错误、429 并发、带 `ErrorCode` 的 Cqrs 错误体，自定义 mapper 收到的也是该步骤的响应。Procedure 自身不声明 `TError`。
- `ValidateOnly` 按约定声明为最后一个参数，并透传给每个命令，干跑才有意义。
- **Procedure 不是事务**，每个 Command 各自提交。需要原子的步骤应该合并成一个 Command，在它的 Handler 里用 `IUnitOfWork` 的 `Add/Update/Delete` 加一次 `SaveEntitiesAsync`：同一个 DbContext 作用域内所有仓储暂存的更改都在这一个事务里提交，期间派发的领域事件处理器也在同一个事务里执行。降低部分失败影响的手段：先把所有步骤干跑一遍再执行，把最不可逆的步骤放在最后，让命令尽量幂等。
- 锁不重入：Procedure 实现 `ILockableRequest` 时，内层命令不要再对同一个 key 加锁，否则内层会拿到 429。
- 不要并行 `Send`：步骤共享同一个 scoped `DbContext`。

映射端点：

```csharp
v1.MapPostProcedure<ImportOrdersProcedure>("orders:import");                        // 请求体绑定
v1.MapPutProcedure<AssignReviewerProcedure>("posts/{postId:long}:assignReviewer");  // 幂等
v1.MapPostProcedure("invoices/{invoiceId:long}:close",                              // 路由 + 请求体
    (long invoiceId, [FromBody] CloseInvoicePayload payload) => new CloseInvoiceProcedure(invoiceId, payload.Reason));
```

- HTTP 方法显式指定：非幂等用 `POST`，幂等用 `PUT`，不按名字前缀推断。其它动词用 `MapProcedure(route, handler, method)`。
- 控制器里用 `HandleProcedureResponse(response)`，语义与 `HandleCommandResponse` 一致。

## 3. Composition：Web 层的只读编排

```csharp
public record GetPostDetailComposition(long PostId) : IComposition<PostDetailDto>;

public sealed class GetPostDetailCompositionHandler(ISender sender, IUserService users)
    : ICompositionHandler<GetPostDetailComposition, PostDetailDto>
{
    /// <inheritdoc />
    public async Task<PostDetailDto?> Handle(GetPostDetailComposition request, CancellationToken cancellationToken)
    {
        var post = await sender.Send(new GetPostQuery(request.PostId), cancellationToken);
        if (post is null)
        {
            return null;
        }

        var author = await users.GetUserAsync(post.AuthorId, cancellationToken);
        return new PostDetailDto(post, author);
    }
}

v1.MapComposition<GetPostDetailComposition>("posts/{postId:long}/detail");
```

- 响应直接是 `TView`：没有 `TError`，返回 `null` 时是 404，与 `IQuery<TView>` 一致。列表形态的组合返回空集合，不要返回 `null`。需要校验入参时实现 `IValidatable`：校验失败时 Handler 不执行，HTTP 返回 400（与命令的校验失败一致），MCP 工具返回 `isError: true`，进程内调用则抛出 `RequestValidationException`（继承 `ApiControllerBase` 的控制器会把它映射为 400）。
- `MapComposition<T>` 的用法与 `MapQuery<T>` 相同：`[AsParameters]` 绑定，支持 `MapNullableRouteParameter.Enable` 和 `enableHead`。
- 它继承了 `IEnrichableRequest`，Enricher 照常生效；也可以实现 `ICachableRequest`。组合要调用多个数据源，是最值得加缓存的一类请求。

### 把已有的分页查询包装成游标分页

两种场景适合在 Web 层把现成的 `IPageableQuery` 包装成游标分页，原查询不用改动：一是 MCP 工具更适合用游标翻页，模型只需回传 `nextCursor`；二是过滤条件依赖外部服务——本聚合用偏移分页取数，再调外部服务过滤，保留符合条件的元素，不够 `limit` 就继续取下一页。

```csharp
public record ListVisiblePostsComposition(int? AuthorId = null, int? Limit = null, string? Cursor = null)
    : ICursorPagedComposition<PostDto>;

public sealed class ListVisiblePostsCompositionHandler(ISender sender, IPermissionService permissions)
    : CursorPagedCompositionHandlerBase<ListVisiblePostsComposition, ListPostsQuery, PostDto>(sender)
{
    // 把组合请求转换成已有的分页查询，分页参数由基类填充
    protected override ListPostsQuery CreatePageQuery(
        ListVisiblePostsComposition request,
        PagingParams? pagingParams)
        => new(AuthorId: request.AuthorId, PagingParams: pagingParams);

    // 可选：用外部服务过滤每一页的元素，返回的元素必须来自这一页
    protected override async Task<IReadOnlyList<PostDto>> FilterAsync(
        ListVisiblePostsComposition request,
        IReadOnlyList<PostDto> items,
        CancellationToken cancellationToken)
        => await permissions.FilterVisibleAsync(items, cancellationToken);

    // 可选：过滤之后满足条件的总数未知，返回 null；也可以返回自己算出的总数
    protected override Task<int?> GetTotalCountAsync(
        ListVisiblePostsComposition request,
        PagedList<PostDto> page,
        CancellationToken cancellationToken)
        => Task.FromResult<int?>(null);
}

v1.MapComposition<ListVisiblePostsComposition>("posts:visible");
```

- 游标是底层查询已被消费的条数，调用方原样回传 `nextCursor`。覆写了 `FilterAsync` 时基类会继续取下一页，直到凑够 `limit` 或底层数据取完。回传 `prevCursor`（负数）则向前翻页：从游标位置逐页向前扫描底层查询，同样经过 `FilterAsync`。
- `TotalCount` 默认是底层查询的总数，由 `GetTotalCountAsync` 决定，每次请求只调用一次。过滤之后满足条件的总数通常不再准确，覆写它返回 `null`（未知），或者自己算出的总数。
- 过滤后保留的比例较低时，覆写 `GetInnerPageSize(limit)` 调大每次从底层取数的条数，减少往返。
- `limit=0` 只取总数；不传 `limit` 则返回全部。
- HTTP、MCP、ServiceAgent 的用法与游标查询一致：`?limit=&cursor=`，MCP 工具的参数是 `cursor`/`limit`，结果里的 `hasNext`/`hasPrev` 表示是否还有下一页/上一页，生成 `Task<CursorPagedList<PostDto>> ListVisiblePostsAsync(int? authorId = null, string? cursor = null, int? limit = null)`。

## 4. MCP 工具与 Agent

```csharp
var invoices = app.MapMcpToolGroup("invoices");
invoices.MapMcpTool("close", (long id, string? reason = null) => new CloseInvoiceProcedure(id, reason), "Close an invoice.");
invoices.MapMcpTool<GetPostDetailComposition>("detail");
```

- `MapMcpTool<T>` 对 Procedure 和 Composition 同样可用。步骤失败时报告的是该步骤的错误，Composition 工具标注为只读。
- 失败的调用返回 `isError: true` 的工具结果（命令失败、Procedure 的步骤失败、校验失败），`content` 里是描述错误的 JSON，例如校验失败是 `{"error":"validation","message":"Id 必须大于 0","fields":{"Id":["Id 必须大于 0"]}}`，模型据此修正参数。查不到仍是普通结果（`not found`）。
- Agent 自己就是编排器（`ICqrsAgent` 实现了 `IOrchestration`），由模型决定调用哪些工具，所以 Procedure 和 Composition 不会暴露成 Agent 的工具。

## 5. ServiceAgent

Procedure 端点生成的方法去掉 `Procedure` 后缀，返回 `CommandResponse<TView?, TError>`，错误码来自失败的那个 Command；Composition 端点像查询一样生成。详见 [setup-service-agent](setup-service-agent.md)。

## 6. 单元测试

Procedure 的 Handler 直接 `new` 出来，用 `Substitute.For<ISender>()` 按请求类型配置返回值：

```csharp
var sender = Substitute.For<ISender>();
sender.Send(Arg.Any<CloseInvoiceCommand>(), Arg.Any<CancellationToken>())
    .Returns(CommandResponse<InvoiceError>.Fail(InvoiceError.InvalidStatus));
var handler = new CloseInvoiceProcedureHandler(sender);

var response = await handler.Handle(new CloseInvoiceProcedure(1), CancellationToken.None);

Assert.False(response.IsSuccess());
Assert.Equal(InvoiceError.InvalidStatus,
    Assert.IsType<CommandResponse<InvoiceError>>(response.Failure).ErrorCode);
```

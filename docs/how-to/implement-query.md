# How-to：实现查询

**场景**：为资源提供读接口——单项、分页列表、批量获取；涉及分页、排序、DTO 映射。

## 三个约定

1. **一个资源三种查询**：`GetEntityQuery`（按 Id 取单个）、`ListEntitiesQuery`（分页列表）、`BatchGetEntitiesQuery`（按 Id 批量取）。
2. **参数化优先**：新增需求先考虑给现有查询加可选参数（`int?`、数组参数），而不是新建一个几乎相同的查询。
3. **查询不报错**：查不到返回 `null`（HTTP 404）或空集合，方便缓存；明显不合法的参数（如空 Id）提前返回空值，避免无谓的数据库查询。需要把非法参数明确报给调用方时（例如 MCP 工具要让模型知道哪个参数错了），让查询实现 `IValidatable`：校验在管道最外层执行、先于缓存，失败时 Handler 不执行、缓存不写入，HTTP 返回 400，MCP 工具返回 `isError: true`。

## GetEntityQuery：单项查询

```csharp
public record GetInvoiceQuery(long InvoiceId) : IQuery<InvoiceDto?>;

public class GetInvoiceQueryHandler(IInvoiceRepository repository)
    : IQueryHandler<GetInvoiceQuery, InvoiceDto?>
{
    public async Task<InvoiceDto?> Handle(GetInvoiceQuery request, CancellationToken cancellationToken)
    {
        return await repository.NoTrackingQueryable
            .Where(x => x.Id == request.InvoiceId)
            .ProjectToType<InvoiceDto>()          // Mapster 服务端投影
            .FirstOrDefaultAsync(cancellationToken);
    }
}
```

- 查询一律走 `NoTrackingQueryable`，在 Handler 里自由组装条件（仓储不提供查询方法）。
- `ProjectToType<TDto>` 在数据库端完成投影；导航属性的展开交给 Mapster 配置（见下文），不需要显式 `Include`。

## ListEntitiesQuery：分页列表

```csharp
public record ListCorporationOrdersQuery(
    int? CorpId = null,
    bool? IsGift = null,
    CorporationOrderPayStatus[]? PayStatuses = null,
    string? Search = null,
    PagingParams? PagingParams = null,
    string? OrderByString = null) : IPageableModelQuery<CorporationOrderDto>;

public class ListCorporationOrdersQueryHandler(
    ICorporationOrderRepository orderRepository,
    ICorporationContractRepository contractRepository)
    : EfPageableModelQueryHandler<ListCorporationOrdersQuery, CorporationOrder, CorporationOrderDto>
{
    protected override IQueryable<CorporationOrder> DefaultOrderBy(
        ListCorporationOrdersQuery query,
        IQueryable<CorporationOrder> queryable)
        => queryable.OrderByDescending(x => x.Id);

    protected override IQueryable<CorporationOrder> Filter(ListCorporationOrdersQuery query)
    {
        var queryable = orderRepository.NoTrackingQueryable;
        if (query.CorpId is { } corpId)
            queryable = queryable.Where(x => x.CorpId == corpId);
        if (query.PayStatuses?.Length > 0)
            queryable = queryable.Where(x => query.PayStatuses.Contains(x.PayStatus));
        if (string.IsNullOrWhiteSpace(query.Search) == false)
        {
            var keyword = query.Search.Trim();
            queryable = long.TryParse(keyword, out var id)
                ? queryable.Where(x => x.Id == id)
                : queryable.Where(x => x.Corporation.Name.Contains(keyword));
        }
        return queryable;
    }
}
```

基类 `EfPageableQueryHandler<TQuery, TEntity, TView>`（DTO 实现 `IModel` 时用 `EfPageableModelQueryHandler`）负责解析 `OrderByString`、计数、分页与 Mapster 投影，只需要实现 `Filter` 和 `DefaultOrderBy`。

`PagingParams` 由框架从路由或查询字符串自动绑定（`?pageIndex=1&pageSize=20`）。两个内建行为：

- **`pageSize=0` 只取总数**：返回的 `PagedList` 只填 `TotalCount`，`Items` 为空。统计数量不需要单独的 Count 查询。
- **负数 `pageIndex` 倒序取页**：按默认排序的反方向分页（用于"最近 N 条"类需求，可覆写 `DefaultReverseOrderBy`）。

## 游标分页：ICursorPagedQuery

深翻页、无限滚动，或数据在翻页期间会增删的列表用游标分页，不会像偏移分页那样出现重复或漏项。查询实现 `ICursorPagedQuery<TDto>`（DTO 实现 `IModel` 时用 `ICursorPagedModelQuery<TDto>`），直接声明 `Limit` 和 `Cursor` 两个参数，Handler 继承 `EfCursorPagedQueryHandler`（或 `EfCursorPagedModelQueryHandler`）：

```csharp
public record ListFeedPostsQuery(int? AuthorId = null, int? Limit = null, string? Cursor = null)
    : ICursorPagedModelQuery<PostDto>;

public class ListFeedPostsQueryHandler(IPostRepository postRepository)
    : EfCursorPagedModelQueryHandler<ListFeedPostsQuery, Post, PostDto>
{
    // 游标键决定排序，最后一项必须是唯一键
    protected override IReadOnlyList<OrderBySegment> CursorKeys { get; } =
    [
        OrderBySegment.Create<PostDto, DateTimeOffset>(isDesc: true, x => x.DateAdded),
        OrderBySegment.Create<PostDto, int>(isDesc: true, x => x.Id),
    ];

    // 复合键需要 Base64 编码
    protected override CursorEncoding CursorEncoding => CursorEncoding.Base64;

    protected override IQueryable<Post> Filter(ListFeedPostsQuery query)
    {
        var queryable = postRepository.NoTrackingQueryable;
        if (query.AuthorId is { } authorId)
            queryable = queryable.Where(x => x.AuthorId == authorId);
        return queryable;
    }
}
```

`Limit` 和 `Cursor` 对应查询字符串里的 `limit` 和 `cursor`，它们是查询上的普通属性，Minimal API 和 MVC 控制器都原生绑定。调用方把上一页返回的 `nextCursor` 或 `prevCursor` 原样回传给 `cursor`：

```http
GET /feed/posts?limit=20                      → 第一页
GET /feed/posts?limit=20&cursor=<nextCursor>  → 下一页
GET /feed/posts?limit=20&cursor=<prevCursor>  → 上一页
```

响应为 `CursorPagedList<TDto>`：`{ "items": [...], "nextCursor": "...", "hasNext": true, "prevCursor": "...", "hasPrev": true, "totalCount": 132 }`。几点约定：

- **游标键**是 DTO 上的属性，并且实体上要有同名同类型的属性（`Id`、`DateAdded` 这类），排序和键集过滤因此在投影之前完成。排序是固定的，不支持 `OrderByString`。
- **编码方式**：默认 `CursorEncoding.Plain`，游标就是单个键的值（`cursor=12345`），只支持一个游标键；复合键时覆写为 `CursorEncoding.Base64`，游标不透明，并带有游标键的指纹。
- **向前翻页**：上一页的游标带 `-` 前缀（`cursor=-12345`），和下一页的游标回传到同一个参数，调用方不需要区分方向。值本身以 `-` 或 `~` 开头时用 `~` 转义（例如负数 Id 的游标是 `cursor=~-5`）。向前翻页按相反的方向键集查询，不增加查询次数。
- `hasNext`/`hasPrev` 与 `nextCursor`/`prevCursor` 对应，MCP 这类省略 `null` 字段的场景靠它们判断是否继续翻页。`hasPrev` 假定游标之前的数据仍然存在（发出游标时它们存在），期间被删除时向前翻页可能得到空页，空页带有指回原方向的游标。
- **无效游标**（无法解析，或游标键已变化）会被忽略，从第一页开始，不报错。
- `limit=0` 只取总数；不传 `limit` 则不分页返回全部。每个分页请求各执行一次 COUNT 和一次分页查询。
- 需要缓存时把 `Limit` 和 `Cursor` 放进 `GetCacheKeyParameters()`。

MCP 和 AgentFramework 工具里的 `limit` 是可选的：模型不传时由服务端决定页大小（`MaxPageSize`，默认 20），超出时也截断到它。ServiceAgent 为游标端点生成 `Task<CursorPagedList<PostDto>> ListFeedPostsAsync(int? authorId = null, string? cursor = null, int? limit = null)`。

已有的偏移分页查询不方便改动时（例如取数后还要调外部服务过滤），可以在 Web 层用 `ICursorPagedComposition` 把它包装成游标分页，见 [编排命令与查询](orchestrate-commands.md)。

## BatchGetEntitiesQuery：批量查询

```csharp
public record BatchGetInvoicesQuery(long[] Ids) : IListQuery<List<InvoiceDto>>;

public class BatchGetInvoicesQueryHandler(IInvoiceRepository repository)
    : IListQueryHandler<BatchGetInvoicesQuery, List<InvoiceDto>>
{
    public async Task<List<InvoiceDto>> Handle(BatchGetInvoicesQuery request, CancellationToken ct)
        => await repository.NoTrackingQueryable
            .Where(x => request.Ids.Contains(x.Id))
            .ProjectToType<InvoiceDto>()
            .ToListAsync(ct);
}
```

HTTP 侧映射为 `GET /invoices:batchGet?ids=1&ids=2`，ServiceAgent 生成 `BatchGetInvoicesAsync(long[] ids)`。

## 不分页的小列表：IListQuery

预期很小、不需要分页的一对多查询（省市列表、地址列表）直接用 `IListQuery<TList>`，并显式指明集合类型，减少调用方判空：

```csharp
public record ListProvincesQuery() : IListQuery<List<ProvinceDto>>;
public record GetUserAddressesQuery(Guid UserId) : IListQuery<Dictionary<string, AddressDto>>;
```

## 排序：注册白名单

`OrderByString`（`-dateAdded` 降序、`id` 升序、逗号分隔多字段）只能使用注册过的字段。集中在一个静态方法里注册，启动时调用：

```csharp
public static class ServiceInjector
{
    public static IServiceCollection ConfigureOrderByString(this IServiceCollection services)
    {
        OrderBySegmentConfig.RegisterSortableProperty<InvoiceRecord, DateTimeOffset>(
            nameof(InvoiceRecord.DateAdded), o => o.DateAdded);
        OrderBySegmentConfig.RegisterSortableProperty<CorporationOrder, int>(
            "payStatus", x => x.PayStatus);
        return services;
    }
}
```

## 映射：Mapster

同名字段自动映射，导航属性由 Mapster 自动展开投影，**不要**为此写 `Include`。需要定制时集中配置，同样以静态方法在启动时调用：

```csharp
public static IServiceCollection ConfigureMapster(this IServiceCollection services)
{
    TypeAdapterConfig<Corporation, CorporationDto>.NewConfig()
        .Map(dest => dest.CorpName, src => src.Corporation.Name)
        .Map(dest => dest.SignerCount, src => src.Signers.Count);
    TypeAdapterConfig<BlogPost, BlogPostDto>.NewConfig()
        .Map(dest => dest.Tags, src => src.Tags.Where(t => t.IsActive).Select(t => t.Name));
    return services;
}
```

注意：软删除过滤由 EF QueryFilter 全局处理，查询与 Mapster 配置里都不要再手写 `x.Deleted == false`。

单元测试里调用 `Adapt`/`ProjectToType` 前，需要用 `[ModuleInitializer]` 调一次上面的配置方法，保证与生产行为一致。

## 查询结果需要外部数据？

不要在查询 Handler 里调外部服务/其他数据库——定义 Enricher，见 [enrich-query-results](enrich-query-results.md)。需要缓存见 [cache-queries](cache-queries.md)。

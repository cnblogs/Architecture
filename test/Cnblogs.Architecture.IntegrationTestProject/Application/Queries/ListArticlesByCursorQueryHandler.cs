using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Models;
using Mapster;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

public class ListArticlesByCursorQueryHandler<TDto> : ICursorPagedModelQueryHandler<ListArticlesByCursorQuery<TDto>, TDto>
    where TDto : IModel
{
    // 与 TestData.Articles 分开，避免影响依赖文章数量的其他测试。
    // ReSharper disable once StaticMemberInGenericType
    private static readonly ArticleDto[] Articles =
    [
        new() { Id = 1, Title = "文章一" },
        new() { Id = 2, Title = "文章二" },
        new() { Id = 3, Title = "文章三" },
        new() { Id = 4, Title = "文章四" },
        new() { Id = 5, Title = "文章五" },
    ];

    // 游标是文章的 Id（明文），带 - 前缀的游标向前翻页；无效游标视为从头开始。
    // ReSharper disable once StaticMemberInGenericType
    private static readonly OrderBySegment IdKey = OrderBySegment.Create<ArticleDto, int>(false, x => x.Id);

    /// <inheritdoc />
    public Task<CursorPagedList<TDto>> Handle(ListArticlesByCursorQuery<TDto> request, CancellationToken cancellationToken)
    {
        if (request.Limit is not { } limit)
        {
            var all = Articles.Adapt<List<TDto>>();
            return Task.FromResult(new CursorPagedList<TDto>(all, null, null, all.Count));
        }

        if (limit <= 0)
        {
            return Task.FromResult(new CursorPagedList<TDto>([], null, null, Articles.Length));
        }

        var hasCursor = CursorEncoder.TryDecode(CursorEncoding.Plain, request.Cursor, [IdKey], out var values, out var isPrevious);
        var lastId = hasCursor ? (int)values![0]! : 0;
        var page = (isPrevious
                ? Articles.Where(x => x.Id < lastId).OrderByDescending(x => x.Id)
                : Articles.Where(x => x.Id > lastId).OrderBy(x => x.Id))
            .Take(limit + 1)
            .ToList();

        string? nextCursor;
        string? prevCursor;
        if (isPrevious)
        {
            var hasPrev = page.Count > limit;
            if (hasPrev)
            {
                page.RemoveAt(limit);
            }

            page.Reverse();
            prevCursor = hasPrev ? CursorEncoder.EncodePrevious(CursorEncoding.Plain, [IdKey], [page[0].Id]) : null;
            nextCursor = CursorEncoder.Encode(CursorEncoding.Plain, [IdKey], [page.Count > 0 ? page[^1].Id : lastId]);
        }
        else
        {
            var hasNext = page.Count > limit;
            if (hasNext)
            {
                page.RemoveAt(limit);
            }

            nextCursor = hasNext ? CursorEncoder.Encode(CursorEncoding.Plain, [IdKey], [page[^1].Id]) : null;
            prevCursor = hasCursor ? CursorEncoder.EncodePrevious(CursorEncoding.Plain, [IdKey], [page.Count > 0 ? page[0].Id : lastId]) : null;
        }

        return Task.FromResult(new CursorPagedList<TDto>(page.Adapt<List<TDto>>(), nextCursor, prevCursor, Articles.Length));
    }
}

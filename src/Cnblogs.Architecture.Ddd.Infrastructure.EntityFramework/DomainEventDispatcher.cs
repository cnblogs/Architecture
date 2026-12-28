using Cnblogs.Architecture.Ddd.Domain.Abstractions;

using Microsoft.EntityFrameworkCore;

namespace Cnblogs.Architecture.Ddd.Infrastructure.EntityFramework;

/// <summary>
///     发布领域事件的扩展方法。
/// </summary>
public static class DomainEventDispatcher
{
    /// <summary>
    ///     获取 <paramref name="ctx" /> 中带有领域事件的实体，不会清除实体中的领域事件。
    ///     即将被硬删除的实体在保存后会解除跟踪，需要在保存前调用才能取得它们的事件。
    /// </summary>
    /// <param name="ctx">当前 <see cref="DbContext" />。</param>
    /// <returns>带有领域事件的实体。</returns>
    public static List<IDomainEventSource> ExtractDomainEventSources(this DbContext ctx)
    {
        var domainEntities = ctx.ChangeTracker
            .Entries<IDomainEventSource>()
            .Where(x => x.Entity.DomainEvents != null && x.Entity.DomainEvents.Any())
            .Select(x => x.Entity)
            .ToList();

        return domainEntities;
    }
}
using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     <see cref="CqrsInjector"/> 的扩展方法，用于启用后台队列。
/// </summary>
public static class BackgroundWorkerInjector
{
    /// <summary>
    ///     启用后台队列：注册 <see cref="IBackgroundWorker"/> 和依次执行排队请求的 <see cref="BackgroundWorkerHostedService"/>。
    ///     每个会用到 <see cref="IBackgroundWorker"/> 的宿主（例如派发领域事件的处理器所在的应用）都需要调用它。
    /// </summary>
    /// <param name="injector"><see cref="CqrsInjector"/>。</param>
    /// <param name="configure">后台队列的配置。</param>
    /// <returns><paramref name="injector"/>，用于链式调用。</returns>
    /// <example>
    ///     builder.Services.AddCqrs(typeof(CreateArticleCommand).Assembly)
    ///         .AddBackgroundWorker(o =&gt; o.Capacity = 2000);
    /// </example>
    public static CqrsInjector AddBackgroundWorker(
        this CqrsInjector injector,
        Action<BackgroundWorkerOptions>? configure = null)
    {
        injector.Services.AddOptions();
        injector.Services.TryAddSingleton<InMemoryBackgroundWorker>();
        injector.Services.TryAddSingleton<IBackgroundWorker>(sp => sp.GetRequiredService<InMemoryBackgroundWorker>());
        injector.Services.AddHostedService<BackgroundWorkerHostedService>();
        if (configure != null)
        {
            injector.Services.Configure(configure);
        }

        return injector;
    }
}

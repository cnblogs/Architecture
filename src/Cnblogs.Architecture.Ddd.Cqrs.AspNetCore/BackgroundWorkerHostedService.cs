using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     从 <see cref="InMemoryBackgroundWorker"/> 中依次取出请求并在后台执行的服务。
/// </summary>
/// <remarks>
///     每个请求都在新的作用域中通过 <c>IMediator.Send</c> 执行。单个请求失败只会记录日志，不影响后面的请求，
///     也不会让宿主停止运行。
/// </remarks>
public sealed partial class BackgroundWorkerHostedService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly InMemoryBackgroundWorker _worker;
    private readonly ILogger<BackgroundWorkerHostedService> _logger;

    /// <summary>
    ///     创建一个 <see cref="BackgroundWorkerHostedService"/>。
    /// </summary>
    /// <param name="serviceProvider">服务提供器，用于为每个请求创建作用域。</param>
    /// <param name="worker">后台队列。</param>
    /// <param name="logger">日志。</param>
    public BackgroundWorkerHostedService(
        IServiceProvider serviceProvider,
        InMemoryBackgroundWorker worker,
        ILogger<BackgroundWorkerHostedService> logger)
    {
        _serviceProvider = serviceProvider;
        _worker = worker;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogBackgroundWorkerStarted();
        try
        {
            // 每处理完一个请求都检查一次停机信号：停机时已经开始的请求结束后，不再取新的请求。
            while (stoppingToken.IsCancellationRequested == false)
            {
                // 去重键在出队时释放：执行期间入队的同键请求会排在后面再执行一次，执行期间发生的变更不会被漏掉。
                await RunJobAsync(await _worker.Reader.ReadAsync(stoppingToken), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // 宿主正在停止
        }

        var pendingCount = _worker.PendingCount;
        if (pendingCount > 0)
        {
            LogStoppedWithPendingRequests(pendingCount);
        }
    }

    private async Task RunJobAsync(BackgroundJob job, CancellationToken stoppingToken)
    {
        var cancellation = _worker.Start(job);
        if (cancellation == null)
        {
            // 等待期间被取消
            return;
        }

        BackgroundJobStatus status;
        string? errorMessage = null;
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, cancellation.Token))
        {
            try
            {
                await using var scope = _serviceProvider.CreateAsyncScope();
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var response = await mediator.Send(job.Request, linked.Token);
                if (response is CommandResponse commandResponse && commandResponse.IsSuccess() == false)
                {
                    status = BackgroundJobStatus.Failed;
                    errorMessage = commandResponse.GetErrorMessage();
                    LogRequestFailed(job.Request, errorMessage);
                }
                else
                {
                    status = BackgroundJobStatus.Succeeded;
                }
            }
            catch (Exception e)
            {
                if (e is OperationCanceledException && linked.IsCancellationRequested)
                {
                    // 宿主正在停止，或者任务被 TryCancel 取消
                    status = BackgroundJobStatus.Cancelled;
                    LogRequestCancelled(job.Request);
                }
                else
                {
                    status = BackgroundJobStatus.Failed;
                    errorMessage = e.Message;
                    LogRequestThrown(e, job.Request);
                }
            }
        }

        _worker.Complete(job, status, errorMessage);
    }

    [LoggerMessage(LogLevel.Information, "Background worker running")]
    partial void LogBackgroundWorkerStarted();

    [LoggerMessage(LogLevel.Warning, "----- Background request failed, Request: {@Request}, Message: {Message}")]
    partial void LogRequestFailed(IBaseRequest request, string message);

    [LoggerMessage(LogLevel.Error, "----- Background request thrown, Request: {@Request}")]
    partial void LogRequestThrown(Exception exception, IBaseRequest request);

    [LoggerMessage(LogLevel.Information, "Background request cancelled, Request: {@Request}")]
    partial void LogRequestCancelled(IBaseRequest request);

    [LoggerMessage(LogLevel.Warning, "Background worker stopped with {PendingCount} requests still waiting in the queue")]
    partial void LogStoppedWithPendingRequests(int pendingCount);
}

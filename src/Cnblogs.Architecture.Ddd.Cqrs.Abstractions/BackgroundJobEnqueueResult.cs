namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     入队的结果。
/// </summary>
/// <param name="DeduplicationKey">本次请求的去重键：传入的键，没有传入时是自动生成的键。</param>
/// <param name="Enqueued">本次请求是否已入队，因去重被跳过时为 <c>false</c>。</param>
public readonly record struct BackgroundJobEnqueueResult(string DeduplicationKey, bool Enqueued);

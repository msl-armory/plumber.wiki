namespace Queue.Worker;

internal interface IMessageSource
{
    IAsyncEnumerable<QueueMessage> ReadAllAsync(CancellationToken cancellationToken);
    ValueTask WriteAsync(QueueMessage message, CancellationToken cancellationToken);
}

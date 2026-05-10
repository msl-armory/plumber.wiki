using System.Threading.Channels;

namespace Queue.Worker;

internal sealed class ChannelMessageSource : IMessageSource
{
    private readonly Channel<QueueMessage> channel = Channel.CreateBounded<QueueMessage>(
        new BoundedChannelOptions(capacity: 1024)
        {
            FullMode = BoundedChannelFullMode.Wait,
        });

    public IAsyncEnumerable<QueueMessage> ReadAllAsync(CancellationToken cancellationToken) =>
        channel.Reader.ReadAllAsync(cancellationToken);

    public ValueTask WriteAsync(QueueMessage message, CancellationToken cancellationToken) =>
        channel.Writer.WriteAsync(message, cancellationToken);
}

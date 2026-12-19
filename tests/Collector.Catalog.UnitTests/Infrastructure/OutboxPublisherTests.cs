using Collector.Catalog.Api.Infrastructure.Outbox;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Collector.Catalog.UnitTests.Infrastructure;

public sealed class OutboxPublisherTests
{
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(4, 16)]
    [InlineData(5, 30)]
    [InlineData(1000, 30)]
    public void Retry_delay_grows_exponentially_up_to_the_ceiling(int consecutiveFailures, int expectedSeconds)
    {
        var publisher = new OutboxPublisher(
            scopeFactory: null!,
            rabbitMq: null!,
            Options.Create(new OutboxOptions { MaxRetryDelay = TimeSpan.FromSeconds(30) }),
            TimeProvider.System,
            telemetry: null!,
            NullLogger<OutboxPublisher>.Instance);

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), publisher.RetryDelay(consecutiveFailures));
    }
}

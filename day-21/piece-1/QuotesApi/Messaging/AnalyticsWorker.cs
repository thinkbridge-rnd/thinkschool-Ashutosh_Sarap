using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace QuotesApi.Messaging;

public class AnalyticsWorker(
    ServiceBusClient client,
    IServiceScopeFactory scopeFactory,
    IOptions<ServiceBusOptions> options,
    ILogger<AnalyticsWorker> logger)
    : QuoteEventWorker(client, scopeFactory, options, options.Value.AnalyticsSubscription, logger)
{
    //SIMULATED: stands in for updating statistics
    protected override async Task HandleAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        logger.LogInformation("Simulated analytics recorded for quote {QuoteId}", quoteEvent.QuoteId);
    }
}

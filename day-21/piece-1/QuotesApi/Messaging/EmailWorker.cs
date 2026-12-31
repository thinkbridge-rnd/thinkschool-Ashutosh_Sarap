using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace QuotesApi.Messaging;

public class EmailWorker(
    ServiceBusClient client,
    IServiceScopeFactory scopeFactory,
    IOptions<ServiceBusOptions> options,
    ILogger<EmailWorker> logger)
    : QuoteEventWorker(client, scopeFactory, options, options.Value.EmailSubscription, logger)
{
    //SIMULATED: stands in for sending an email
    protected override async Task HandleAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        logger.LogInformation("Simulated email sent for quote {QuoteId}", quoteEvent.QuoteId);
    }
}

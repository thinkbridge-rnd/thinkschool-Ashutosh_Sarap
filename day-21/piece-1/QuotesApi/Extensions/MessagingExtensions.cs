using Azure.Identity;
using Azure.Messaging.ServiceBus;
using QuotesApi.Messaging;

namespace QuotesApi.Extensions;

public static class MessagingExtensions
{
    //required: true in Azure, where a missing namespace must stop the app rather than drop events
    public static IServiceCollection AddMessaging(
        this IServiceCollection services,
        IConfiguration configuration,
        bool required)
    {
        var section = configuration.GetSection(ServiceBusOptions.SectionName);
        services.Configure<ServiceBusOptions>(section);
        services.AddScoped<IMessageDeduplicationService, MessageDeduplicationService>();

        var fullyQualifiedNamespace = section[nameof(ServiceBusOptions.FullyQualifiedNamespace)];
        if (string.IsNullOrWhiteSpace(fullyQualifiedNamespace))
        {
            if (required)
            {
                throw new InvalidOperationException("ServiceBus FullyQualifiedNamespace is missing");
            }

            //No OutboxRelay either: events stay pending until a namespace is configured
            services.AddSingleton<IQuoteEventPublisher, UnconfiguredQuoteEventPublisher>();
            return services;
        }

        //One client (one AMQP connection) for the publisher and both workers; the container disposes it.
        //The credential is the managed identity in Azure and the Azure CLI login on a developer's machine.
        services.AddSingleton(_ => new ServiceBusClient(
            fullyQualifiedNamespace,
            new DefaultAzureCredential()));
        services.AddSingleton<IQuoteEventPublisher, QuoteEventPublisher>();
        services.AddHostedService<OutboxRelay>();
        services.AddHostedService<EmailWorker>();
        services.AddHostedService<AnalyticsWorker>();

        return services;
    }
}

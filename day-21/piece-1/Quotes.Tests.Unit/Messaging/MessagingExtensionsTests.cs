using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QuotesApi.Extensions;
using QuotesApi.Messaging;

namespace Quotes.Tests.Unit.Messaging;

public class MessagingExtensionsTests
{
    private static IServiceCollection AddMessaging(string? fullyQualifiedNamespace, bool required) =>
        new ServiceCollection().AddMessaging(
            new ConfigurationBuilder()
                .AddInMemoryCollection([new("ServiceBus:FullyQualifiedNamespace", fullyQualifiedNamespace)])
                .Build(),
            required);

    [Fact]
    public void NamespaceMissingInAzure_StopsTheAppAtStartup() =>
        FluentActions.Invoking(() => AddMessaging("", required: true))
            .Should().Throw<InvalidOperationException>();

    [Fact]
    public void NamespaceMissingLocally_StartsNoWorkers()
    {
        var services = AddMessaging("", required: false);

        services.Should().NotContain(s => s.ServiceType == typeof(IHostedService));
        services.Single(s => s.ServiceType == typeof(IQuoteEventPublisher))
            .ImplementationType.Should().Be<UnconfiguredQuoteEventPublisher>();
    }

    [Fact]
    public void NamespaceConfigured_RegistersThePublisherTheRelayAndBothWorkers()
    {
        var services = AddMessaging("example.servicebus.windows.net", required: true);

        services.Where(s => s.ServiceType == typeof(IHostedService)).Select(s => s.ImplementationType)
            .Should().Equal(typeof(OutboxRelay), typeof(EmailWorker), typeof(AnalyticsWorker));
        services.Single(s => s.ServiceType == typeof(IQuoteEventPublisher))
            .ImplementationType.Should().Be<QuoteEventPublisher>();
    }
}

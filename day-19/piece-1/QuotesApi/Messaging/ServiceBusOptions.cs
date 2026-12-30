namespace QuotesApi.Messaging;

//The "ServiceBus" configuration section. It holds names only: authentication uses DefaultAzureCredential.
public sealed class ServiceBusOptions
{
    public const string SectionName = "ServiceBus";

    //For example "my-namespace.servicebus.windows.net". Empty means Service Bus is not configured.
    public string FullyQualifiedNamespace { get; set; } = string.Empty;

    public string TopicName { get; set; } = string.Empty;

    public string EmailSubscription { get; set; } = string.Empty;

    public string AnalyticsSubscription { get; set; } = string.Empty;

    //How many messages ONE processor in ONE app instance handles at the same time.
    //More app instances are separate competing consumers, each with its own limit.
    public int MaxConcurrentCalls { get; set; } = 1;
}

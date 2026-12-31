using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Testcontainers.ServiceBus;

namespace Quotes.Tests.Integration.Messaging;

//Microsoft's Service Bus emulator in Docker: a real broker with real locks, delivery counts and
//dead-letter queues, but not Azure. It authenticates with a fixed local connection string, so
//Managed Identity, RBAC and the Bicep are NOT covered here.
public sealed class ServiceBusEmulatorFixture : IAsyncLifetime
{
    public const string Email = "email-subscription";
    public const string Analytics = "analytics-subscription";

    //The emulator creates its entities at startup only, so there is one topic per test
    private const int TopicCount = 10;

    private readonly string _configPath = Path.Combine(Path.GetTempPath(), $"servicebus-{Guid.NewGuid():N}.json");
    private ServiceBusContainer? _container;
    private int _topicsUsed;

    public string NextTopic() => $"topic-{Interlocked.Increment(ref _topicsUsed)}";

    //A separate client is a separate connection, like a separate app instance
    public ServiceBusClient CreateClient() => new(_container!.GetConnectionString());

    public async Task InitializeAsync()
    {
        await File.WriteAllTextAsync(_configPath, CreateConfig());
        _container = new ServiceBusBuilder("mcr.microsoft.com/azure-messaging/servicebus-emulator:latest")
            .WithAcceptLicenseAgreement(true)
            .WithConfig(_configPath)
            .Build();
        await _container.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }

        File.Delete(_configPath);
    }

    //The subscription settings mirror infra/modules/service-bus.bicep
    private static string CreateConfig()
    {
        object Subscription(string name) => new
        {
            Name = name,
            Properties = new
            {
                MaxDeliveryCount = 5,
                LockDuration = "PT1M",
                DefaultMessageTimeToLive = "PT1H",
                DeadLetteringOnMessageExpiration = true,
                RequiresSession = false
            }
        };

        return JsonSerializer.Serialize(new
        {
            UserConfig = new
            {
                Namespaces = new[]
                {
                    new
                    {
                        Name = "sbemulatorns",
                        Topics = Enumerable.Range(1, TopicCount).Select(i => new
                        {
                            Name = $"topic-{i}",
                            Properties = new
                            {
                                DefaultMessageTimeToLive = "PT1H",
                                RequiresDuplicateDetection = false
                            },
                            Subscriptions = new[] { Subscription(Email), Subscription(Analytics) }
                        })
                    }
                },
                Logging = new { Type = "Console" }
            }
        });
    }
}

using OnlineArena.Tests.Infrastructure;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Shared.Messaging;
using Testcontainers.RabbitMq;

namespace OnlineArena.Tests.Messaging;

/// <summary>Én RabbitMQ-container (Testcontainers) delt af alle tests i klassen. Startes kun når Docker-tests skal køre.</summary>
public sealed class RabbitMqFixture : IAsyncLifetime
{
    public const string Image = "rabbitmq:4-management";
    public const string UserName = "arena";
    public const string Password = "arena-test";

    private RabbitMqContainer? _container;
    private IConnection? _admin;

    public RabbitMqOptions Options => new()
    {
        HostName = _container!.Hostname,
        Port = _container.GetMappedPublicPort(5672),
        UserName = UserName,
        Password = Password
    };

    public async Task InitializeAsync()
    {
        if (!DockerFactAttribute.ShouldRun) return;

        _container = new RabbitMqBuilder(Image).WithUsername(UserName).WithPassword(Password).Build();
        await _container.StartAsync();
        _admin = await CreateConnectionFactory(Options).CreateConnectionAsync();
    }

    public static ConnectionFactory CreateConnectionFactory(RabbitMqOptions o) =>
        new() { HostName = o.HostName, Port = o.Port, UserName = o.UserName, Password = o.Password };

    /// <summary>Giver hver test rene køer, selv om containeren deles.</summary>
    public async Task DeleteQueuesAsync(params string[] queues)
    {
        await using var channel = await _admin!.CreateChannelAsync();
        foreach (var queue in queues) await channel.QueueDeleteAsync(queue);
    }

    public async Task DeclareTestQueueAsync(string queue, string routingKey)
    {
        await using var channel = await _admin!.CreateChannelAsync();
        await RabbitConnector.DeclareTopologyAsync(channel, CancellationToken.None);
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);
        await channel.QueueBindAsync(queue, Topology.EventsExchange, routingKey);
    }

    public async Task PublishRawAsync(string routingKey, byte[] body)
    {
        await using var channel = await _admin!.CreateChannelAsync();
        await channel.BasicPublishAsync(Topology.EventsExchange, routingKey, body);
    }

    public async Task<BasicGetResult> GetMessageAsync(string queue, TimeSpan timeout)
    {
        await using var channel = await _admin!.CreateChannelAsync();
        BasicGetResult? result = null;
        await Eventually.UntilAsync(async () => (result = await channel.BasicGetAsync(queue, autoAck: true)) is not null,
            timeout, $"a message in '{queue}'");
        return result!;
    }

    public async Task<uint> MessageCountAsync(string queue)
    {
        await using var channel = await _admin!.CreateChannelAsync();
        return await channel.MessageCountAsync(queue);
    }

    /// <summary>IsReady bliver sand når kanalen er åben – før køen er bundet. Vent derfor på at consumeren er registreret.</summary>
    public async Task WaitForConsumerAsync(string queue)
    {
        await Eventually.UntilAsync(async () =>
        {
            try
            {
                await using var channel = await _admin!.CreateChannelAsync();
                return await channel.ConsumerCountAsync(queue) > 0;
            }
            catch (OperationInterruptedException)
            {
                return false; // køen findes ikke endnu (passiv declare fejler og lukker kanalen)
            }
        }, TimeSpan.FromSeconds(30), $"a consumer on '{queue}'");
    }

    public async Task DisposeAsync()
    {
        if (_admin is not null) await _admin.DisposeAsync();
        if (_container is not null) await _container.DisposeAsync();
    }
}

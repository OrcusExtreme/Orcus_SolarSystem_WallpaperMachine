using OrcusSolarSystemWallpaperMachine.Core.Events;

namespace OrcusSolarSystemWallpaperMachine.Core.Tests;

public sealed class EventBusTests
{
    private sealed record Ping(int Value);

    private sealed record Pong(int Value);

    [Fact]
    public void Messages_reach_subscribers_of_their_type_in_order()
    {
        var bus = new EventBus();
        var log = new List<string>();
        bus.Subscribe<Ping>(p => log.Add($"a{p.Value}"));
        bus.Subscribe<Ping>(p => log.Add($"b{p.Value}"));
        bus.Subscribe<Pong>(p => log.Add($"c{p.Value}"));

        bus.Publish(new Ping(1));
        bus.Publish(new Pong(2));

        Assert.Equal(["a1", "b1", "c2"], log);
    }

    [Fact]
    public void Disposed_subscription_receives_nothing_and_leaves_others_alone()
    {
        var bus = new EventBus();
        int first = 0, second = 0;
        IDisposable subscription = bus.Subscribe<Ping>(_ => first++);
        bus.Subscribe<Ping>(_ => second++);

        subscription.Dispose();
        subscription.Dispose();
        bus.Publish(new Ping(1));

        Assert.Equal((0, 1), (first, second));
    }

    [Fact]
    public void Failing_subscriber_does_not_affect_the_publisher_or_others()
    {
        var errors = new List<Exception>();
        var bus = new EventBus(errors.Add);
        int received = 0;
        bus.Subscribe<Ping>(_ => throw new InvalidOperationException("x"));
        bus.Subscribe<Ping>(_ => received++);

        bus.Publish(new Ping(1));

        Assert.Equal(1, received);
        Assert.IsType<InvalidOperationException>(Assert.Single(errors));
    }

    [Fact]
    public void Subscriptions_may_change_while_a_message_is_delivered()
    {
        var bus = new EventBus();
        int late = 0;
        IDisposable? self = null;
        self = bus.Subscribe<Ping>(_ =>
        {
            self!.Dispose();
            bus.Subscribe<Ping>(_ => late++);
        });

        bus.Publish(new Ping(1));
        Assert.Equal(0, late);
        bus.Publish(new Ping(2));
        Assert.Equal(1, late);
    }

    [Fact]
    public async Task Concurrent_subscribers_are_all_kept()
    {
        var bus = new EventBus();
        int received = 0;

        await Task.WhenAll(Enumerable.Range(0, 64).Select(i => Task.Run(() =>
        {
            IDisposable subscription = bus.Subscribe<Ping>(_ => Interlocked.Increment(ref received));
            if (i % 2 == 0)
                subscription.Dispose();
        })));
        received = 0;
        bus.Publish(new Ping(1));

        Assert.Equal(32, received);
    }
}

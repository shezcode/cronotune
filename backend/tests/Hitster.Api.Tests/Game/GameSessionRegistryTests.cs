using Hitster.Application.Game;
using Hitster.Domain.ValueObjects;

namespace Hitster.Api.Tests.Game;

// The live-truth registry and its per-session lock (spec.md §7.4). Pure in-memory, so no database.
public sealed class GameSessionRegistryTests
{
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly GameSessionRegistry _registry;

    public GameSessionRegistryTests()
    {
        _registry = new GameSessionRegistry(_time);
    }

    private GameSession AddSession()
    {
        var session = new GameSession
        {
            RoomCode = RoomCode.Generate(),
            DeckId = Guid.NewGuid(),
            TargetCards = 10,
            CreatorIdentityId = Guid.NewGuid(),
        };
        Assert.True(_registry.TryAdd(session));
        return session;
    }

    [Fact]
    public async Task WithSessionAsync_WhenCancelledWhileWaiting_DoesNotRunWorkOrStealTheLock()
    {
        var session = AddSession();
        var release = new TaskCompletionSource();
        var holding = new TaskCompletionSource();
        var holder = _registry.WithSessionAsync(session.RoomCode, async _ =>
        {
            holding.SetResult();
            await release.Task;
        });
        await holding.Task;
        using var cancellation = new CancellationTokenSource();
        var ran = false;
        var waiter = _registry.WithSessionAsync(session.RoomCode, _ =>
        {
            ran = true;
            return Task.CompletedTask;
        }, cancellation.Token);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
        release.SetResult();
        await holder;

        Assert.False(ran);
        // The cancelled waiter must not have released a lock it never held: that would admit two callers at once.
        var inside = 0;
        var overlapped = false;
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => _registry.WithSessionAsync(session.RoomCode, async _ =>
        {
            overlapped |= Interlocked.Increment(ref inside) > 1;
            await Task.Delay(20);
            Interlocked.Decrement(ref inside);
        })));
        Assert.False(overlapped);
    }

    [Fact]
    public async Task WithSessionAsync_ForAnUnknownRoom_ReportsNotFoundWithoutRunningWork()
    {
        var ran = false;

        var result = await _registry.WithSessionAsync(RoomCode.Generate(), _ =>
        {
            ran = true;
            return Task.FromResult(42);
        });

        Assert.False(result.Found);
        Assert.False(ran);
    }

    [Fact]
    public async Task WithSessionAsync_RunsWorkAgainstTheSessionAndReturnsItsValue()
    {
        var session = AddSession();

        var result = await _registry.WithSessionAsync(session.RoomCode, s => Task.FromResult(s.Id));

        Assert.True(result.Found);
        Assert.Equal(session.Id, result.Value);
    }

    [Fact]
    public async Task WithSessionAsync_WithoutAResult_ReportsWhetherTheRoomWasFound()
    {
        var session = AddSession();
        var ran = false;

        Assert.True(await _registry.WithSessionAsync(session.RoomCode, _ =>
        {
            ran = true;
            return Task.CompletedTask;
        }));
        Assert.True(ran);

        Assert.False(await _registry.WithSessionAsync(RoomCode.Generate(), _ => Task.CompletedTask));
    }

    [Fact]
    public async Task WithSessionAsync_SerialisesConcurrentWorkOnOneRoom()
    {
        var session = AddSession();
        var shared = 0;

        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() =>
            _registry.WithSessionAsync(session.RoomCode, async _ =>
            {
                var read = shared;
                // Yielding between the read and the write is what lets an unguarded increment lose updates.
                await Task.Yield();
                shared = read + 1;
            }))));

        Assert.Equal(50, shared);
    }

    [Fact]
    public async Task WithSessionAsync_DoesNotBlockWorkOnAnotherRoom()
    {
        var busy = AddSession();
        var other = AddSession();
        var release = new TaskCompletionSource();
        var holding = new TaskCompletionSource();

        var held = _registry.WithSessionAsync(busy.RoomCode, async _ =>
        {
            holding.SetResult();
            await release.Task;
        });
        await holding.Task;

        var result = await _registry.WithSessionAsync(other.RoomCode, _ => Task.FromResult(true))
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(result.Found);
        release.SetResult();
        await held;
    }

    [Fact]
    public async Task Remove_WhileACallerWaitsForTheLock_DoesNotRunItsWork()
    {
        var session = AddSession();
        var release = new TaskCompletionSource();
        var holding = new TaskCompletionSource();
        var waiterRan = false;

        var holder = _registry.WithSessionAsync(session.RoomCode, async _ =>
        {
            holding.SetResult();
            await release.Task;
        });
        await holding.Task;
        var waiter = _registry.WithSessionAsync(session.RoomCode, _ =>
        {
            waiterRan = true;
            return Task.FromResult(1);
        });
        // The waiter has already found the session and is parked on its semaphore, so the re-check after acquiring
        // the lock is what refuses it.

        Assert.True(_registry.Remove(session.RoomCode));
        release.SetResult();
        await holder;

        Assert.False((await waiter).Found);
        Assert.False(waiterRan);
        Assert.True(session.IsRemoved);
    }

    [Fact]
    public void Remove_DropsTheEntry()
    {
        var session = AddSession();

        Assert.True(_registry.Remove(session.RoomCode));

        Assert.False(_registry.TryGet(session.RoomCode, out _));
        Assert.DoesNotContain(session, _registry.Snapshot());
        Assert.False(_registry.Remove(session.RoomCode));
    }

    [Fact]
    public void Snapshot_IsACopyTheScannerCanIterateWhileRoomsComeAndGo()
    {
        var first = AddSession();
        var snapshot = _registry.Snapshot();
        var second = AddSession();

        Assert.Contains(first, snapshot);
        Assert.DoesNotContain(second, snapshot);
        Assert.Contains(second, _registry.Snapshot());
    }

    [Fact]
    public async Task LastActivityAt_IsStampedFromTheClockWheneverWorkRuns()
    {
        var session = AddSession();
        Assert.Equal(_time.GetUtcNow(), session.LastActivityAt);

        _time.Advance(TimeSpan.FromMinutes(7));
        await _registry.WithSessionAsync(session.RoomCode, _ => Task.CompletedTask);

        Assert.Equal(_time.GetUtcNow(), session.LastActivityAt);
    }

    [Fact]
    public async Task LastActivityAt_IsNotTouchedWhenTheRoomIsNotFound()
    {
        var session = AddSession();
        var stamped = session.LastActivityAt;
        _registry.Remove(session.RoomCode);
        _time.Advance(TimeSpan.FromMinutes(7));

        await _registry.WithSessionAsync(session.RoomCode, _ => Task.CompletedTask);

        Assert.Equal(stamped, session.LastActivityAt);
    }

    [Fact]
    public async Task WithSessionAsync_ReleasesTheLockWhenWorkThrows()
    {
        var session = AddSession();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _registry.WithSessionAsync(session.RoomCode, _ => throw new InvalidOperationException()));

        var next = await _registry.WithSessionAsync(session.RoomCode, _ => Task.FromResult(1))
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(next.Found);
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}

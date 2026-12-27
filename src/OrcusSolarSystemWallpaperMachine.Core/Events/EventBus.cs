using System.Collections.Immutable;

namespace OrcusSolarSystemWallpaperMachine.Core.Events;

/// <summary>프로세스 안의 형식별 게시/구독. 받는 쪽은 게시한 스레드에서 호출되므로 오래 걸리는 일은 직접 넘겨야 한다.</summary>
public interface IEventBus
{
    void Publish<T>(T message)
        where T : notnull;

    /// <returns>구독을 끝낼 때 해제할 핸들.</returns>
    IDisposable Subscribe<T>(Action<T> handler)
        where T : notnull;
}

/// <param name="onError">구독자가 던진 예외를 받는다. 한 구독자의 실패가 게시자나 다른 구독자에게 번지지 않는다.</param>
public sealed class EventBus(Action<Exception>? onError = null) : IEventBus
{
    private readonly Lock _gate = new();
    private ImmutableDictionary<Type, ImmutableList<Delegate>> _handlers = ImmutableDictionary<Type, ImmutableList<Delegate>>.Empty;

    public void Publish<T>(T message)
        where T : notnull
    {
        // 불변 목록의 사본을 순회하므로 처리 중에 구독이 바뀌어도 안전하다.
        foreach (Delegate handler in Volatile.Read(ref _handlers).GetValueOrDefault(typeof(T), []))
        {
            try
            {
                ((Action<T>)handler)(message);
            }
            catch (Exception ex)
            {
                onError?.Invoke(ex);
            }
        }
    }

    public IDisposable Subscribe<T>(Action<T> handler)
        where T : notnull
    {
        lock (_gate)
            _handlers = _handlers.SetItem(typeof(T), _handlers.GetValueOrDefault(typeof(T), []).Add(handler));
        return new Subscription(() =>
        {
            lock (_gate)
                _handlers = _handlers.SetItem(typeof(T), _handlers[typeof(T)].Remove(handler));
        });
    }

    private sealed class Subscription(Action remove) : IDisposable
    {
        private Action? _remove = remove;

        public void Dispose() => Interlocked.Exchange(ref _remove, null)?.Invoke();
    }
}

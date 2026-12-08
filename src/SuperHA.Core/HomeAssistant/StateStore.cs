using System.Collections.Concurrent;

namespace SuperHA.Core.HomeAssistant;

/// <summary>Thread-safe snapshot of all entity states, kept current from <c>state_changed</c> events.</summary>
public sealed class StateStore
{
    private readonly ConcurrentDictionary<string, EntityState> _states = new(StringComparer.Ordinal);

    /// <summary>Raised with the entity id whenever a state is added, changed or removed (any thread).</summary>
    public event Action<string>? Changed;

    /// <summary>Raised after <see cref="ReplaceAll"/>, e.g. after a reconnect.</summary>
    public event Action? Reset;

    public int Count => _states.Count;

    public EntityState? Get(string entityId) => _states.GetValueOrDefault(entityId);

    public IReadOnlyCollection<EntityState> All => (IReadOnlyCollection<EntityState>)_states.Values;

    public void ReplaceAll(IEnumerable<EntityState> states)
    {
        _states.Clear();
        foreach (var s in states) _states[s.EntityId] = s;
        Reset?.Invoke();
    }

    public void Set(EntityState state)
    {
        _states[state.EntityId] = state;
        Changed?.Invoke(state.EntityId);
    }

    public void Remove(string entityId)
    {
        if (_states.TryRemove(entityId, out _)) Changed?.Invoke(entityId);
    }
}

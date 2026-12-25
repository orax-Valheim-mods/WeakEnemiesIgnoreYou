using System;
using System.Collections.Generic;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Caches one boolean result computed from a list of loaded players (for
/// example whether any player matches a test) together with a reference
/// snapshot of the list. The cached result is reused only while it is younger
/// than the given maximum age and the list still holds the same references in
/// the same order, so a player joining, leaving, being replaced or moving
/// drops the cached result on the next call without a new hook.
/// </summary>
internal sealed class PlayerListSnapshotCache<T>
    where T : class
{
    private T[] _items = Array.Empty<T>();
    private int _count;
    private float _time = float.NegativeInfinity;
    private bool _value;

    /// <summary>
    /// Returns the cached result when it is still valid for the list, or
    /// recomputes it by calling anyMatch on each item until one returns true.
    /// </summary>
    public bool Get(List<T> items, float now, float maxAge, Predicate<T> anyMatch)
    {
        if (now - _time < maxAge && SameItems(items))
            return _value;
        if (_items.Length < items.Count)
            _items = new T[items.Count];
        bool result = false;
        for (int i = 0; i < items.Count; i++)
        {
            T item = items[i];
            _items[i] = item;
            if (!result && anyMatch(item))
                result = true;
        }
        _count = items.Count;
        _value = result;
        _time = now;
        return result;
    }

    /// <summary>
    /// Drops the cached result so the next Get recomputes it even when the
    /// list and the delay are unchanged.
    /// </summary>
    public void Invalidate()
    {
        _time = float.NegativeInfinity;
    }

    private bool SameItems(List<T> items)
    {
        if (items.Count != _count)
            return false;
        for (int i = 0; i < items.Count; i++)
        {
            if (!ReferenceEquals(items[i], _items[i]))
                return false;
        }
        return true;
    }
}

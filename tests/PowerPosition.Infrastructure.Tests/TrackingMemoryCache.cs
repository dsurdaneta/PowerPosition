using Microsoft.Extensions.Caching.Memory;

namespace PowerPosition.Infrastructure.Tests;

internal class TrackingMemoryCache(TimeProvider timeProvider) : IMemoryCache
{
    private readonly Dictionary<object, (object Value, DateTimeOffset? Expiration)> _entries = [];
    private readonly List<(object Key, DateTimeOffset? Expiration, long? Size)> _storedEntries = [];

    public IReadOnlyList<(object Key, DateTimeOffset? Expiration, long? Size)> StoredEntries => _storedEntries;

    public bool TryGetValue(object key, out object? value)
    {
        if (_entries.TryGetValue(key, out var entry) &&
            (entry.Expiration is null || entry.Expiration > timeProvider.GetUtcNow()))
        {
            value = entry.Value;
            return true;
        }

        value = null;
        return false;
    }

    public ICacheEntry CreateEntry(object key)
    {
        return new TrackingCacheEntry(key, cacheEntry =>
        {
            if (cacheEntry.Value is null)
            {
                return;
            }

            _entries[key] = (cacheEntry.Value, cacheEntry.AbsoluteExpiration);
            _storedEntries.Add((key, cacheEntry.AbsoluteExpiration, cacheEntry.Size));
        });
    }

    public void Remove(object key) => _entries.Remove(key);

    public void Dispose() => _entries.Clear();
}
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace PowerPosition.Infrastructure.Tests;

internal class TrackingCacheEntry(object key, Action<TrackingCacheEntry> onDispose) : ICacheEntry
{
    public object Key { get; } = key;

    public object? Value { get; set; }

    public DateTimeOffset? AbsoluteExpiration { get; set; }

    public TimeSpan? AbsoluteExpirationRelativeToNow { get; set; }

    public TimeSpan? SlidingExpiration { get; set; }

    public IList<IChangeToken> ExpirationTokens { get; } = new List<IChangeToken>();

    public IList<PostEvictionCallbackRegistration> PostEvictionCallbacks { get; } =
        new List<PostEvictionCallbackRegistration>();

    public CacheItemPriority Priority { get; set; }

    public long? Size { get; set; }

    public void Dispose() => onDispose(this);
}
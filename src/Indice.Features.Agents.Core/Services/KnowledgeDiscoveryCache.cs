using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Indice.Features.Agents.Core.Services;

/// <summary>
/// Caches what <see cref="IKnowledgeDiscoveryService"/> reads from the knowledge base (per category scope and language) for
/// <see cref="AgentsOptions.DiscoveryOptions.CacheDuration"/>, or until the knowledge base changes: <see cref="DocumentsService"/>
/// and <see cref="PromptSuggestionsService"/> call <see cref="Invalidate"/> whenever they write, and custom implementations of
/// <see cref="IDocumentsService"/> or <see cref="IPromptSuggestionsService"/> should do the same.
/// </summary>
/// <remarks>
/// The cache is local to the process: on a farm, the other instances catch up when their entries expire. It is a memory cache of its own,
/// at most <see cref="AgentsOptions.DiscoveryOptions.MaxCacheEntries"/> entries, so that callers asking for many categories cannot grow it
/// (or press the host's <see cref="IMemoryCache"/>) without bound.
/// </remarks>
public sealed class KnowledgeDiscoveryCache : IDisposable
{
    private readonly MemoryCache _cache;
    private readonly TimeSpan _duration;
    private CancellationTokenSource _changes = new();

    /// <summary>Creates a new <see cref="KnowledgeDiscoveryCache"/>.</summary>
    public KnowledgeDiscoveryCache(IOptions<AgentsOptions> options) {
        ArgumentNullException.ThrowIfNull(options);
        var discovery = options.Value.Discovery;
        _duration = discovery.CacheDuration;
        _cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = Math.Max(1, discovery.MaxCacheEntries) });
    }

    /// <summary>The cached value of <paramref name="key"/>, read with <paramref name="factory"/> when missing or when caching is off.</summary>
    /// <param name="key">The cache key; a value type or record, so that equal keys share the entry.</param>
    /// <param name="factory">Reads the value from the knowledge base.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<T> GetOrCreateAsync<T>(object key, Func<CancellationToken, Task<T>> factory, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(factory);
        if (_duration <= TimeSpan.Zero) {
            return await factory(cancellationToken);
        }
        if (_cache.TryGetValue(key, out var cached) && cached is T hit) {
            return hit;
        }
        // Taken before reading, so that a change of the knowledge base while reading evicts what was read.
        var changes = Volatile.Read(ref _changes).Token;
        var value = await factory(cancellationToken);
        _cache.Set(key, value, new MemoryCacheEntryOptions {
            AbsoluteExpirationRelativeToNow = _duration,
            Size = 1,
        }.AddExpirationToken(new CancellationChangeToken(changes)));
        return value;
    }

    /// <summary>Evicts everything cached; call it whenever documents or prompt suggestions are added, replaced or removed.</summary>
    public void Invalidate() => Interlocked.Exchange(ref _changes, new CancellationTokenSource()).Cancel();

    /// <inheritdoc />
    public void Dispose() => _cache.Dispose();
}

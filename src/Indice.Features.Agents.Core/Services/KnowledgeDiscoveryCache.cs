using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Core.Services;

/// <summary>
/// Caches what <see cref="IKnowledgeDiscoveryService"/> reads from the knowledge base (per category scope and language) in the host's
/// <see cref="HybridCache"/> for <see cref="AgentsOptions.DiscoveryOptions.CacheDuration"/>, or until the knowledge base changes:
/// <see cref="DocumentsService"/> and <see cref="PromptSuggestionsService"/> call <see cref="InvalidateAsync"/> whenever they write, and
/// custom implementations of <see cref="IDocumentsService"/> or <see cref="IPromptSuggestionsService"/> should do the same.
/// </summary>
/// <remarks>
/// The entries are tagged with <see cref="Tag"/>. Invalidating evicts them from the local cache of the instance that does it and from the
/// distributed cache (when the host configures one); the other instances of a farm catch up when their local entries expire.
/// </remarks>
public sealed class KnowledgeDiscoveryCache
{
    /// <summary>The tag of every entry, removed by <see cref="InvalidateAsync"/>.</summary>
    public const string Tag = "dex:discovery";

    private const string KeyPrefix = "dex:discovery:";
    private static readonly string[] Tags = [Tag];
    private readonly HybridCache _cache;
    private readonly TimeSpan _duration;
    private readonly HybridCacheEntryOptions _entryOptions;
    private long _generation;

    /// <summary>Creates a new <see cref="KnowledgeDiscoveryCache"/>.</summary>
    public KnowledgeDiscoveryCache(HybridCache cache, IOptions<AgentsOptions> options) {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        ArgumentNullException.ThrowIfNull(options);
        _duration = options.Value.Discovery.CacheDuration;
        _entryOptions = new HybridCacheEntryOptions { Expiration = _duration, LocalCacheExpiration = _duration };
    }

    /// <summary>The cached value of <paramref name="key"/>, read with <paramref name="factory"/> when missing or when caching is off.</summary>
    /// <param name="key">The cache key, unique per kind of value and its arguments; it is prefixed so that it does not clash with the host's keys.</param>
    /// <param name="factory">Reads the value from the knowledge base.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <remarks>
    /// Use a sealed type marked <see cref="System.ComponentModel.ImmutableObjectAttribute"/> for <typeparamref name="T"/>, so that the local
    /// cache hands out the same instance instead of deserializing a copy on every hit.
    /// </remarks>
    public async Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(factory);
        if (_duration <= TimeSpan.Zero) {
            return await factory(cancellationToken);
        }
        key = KeyPrefix + key;
        // Taken before reading: a change of the knowledge base while reading evicts what was read, which the tag does not, as the
        // entry is stamped once read.
        var generation = Interlocked.Read(ref _generation);
        var read = false;
        var value = await _cache.GetOrCreateAsync(key, async token => {
            read = true;
            return await factory(token);
        }, _entryOptions, Tags, cancellationToken);
        if (read && Interlocked.Read(ref _generation) != generation) {
            await _cache.RemoveAsync(key, CancellationToken.None);
        }
        return value;
    }

    /// <summary>Evicts everything cached; call it whenever documents or prompt suggestions are added, replaced or removed.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    public ValueTask InvalidateAsync(CancellationToken cancellationToken = default) {
        Interlocked.Increment(ref _generation);
        return _cache.RemoveByTagAsync(Tag, cancellationToken);
    }
}

using Indice.Features.Agents.Core.Services;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Core.Tests;

/// <summary>Discovery caches over a <see cref="HybridCache"/> of their own, registered the way the host does.</summary>
internal static class TestDiscoveryCache
{
    /// <summary>A cache with nothing shared with other tests, with <paramref name="options"/> (the defaults when <c>null</c>).</summary>
    public static KnowledgeDiscoveryCache Create(AgentsOptions? options = null) => Create(options, configureServices: null);

    /// <summary>A cache that caches for <paramref name="duration"/>.</summary>
    public static KnowledgeDiscoveryCache Create(TimeSpan duration) =>
        Create(new AgentsOptions { Discovery = new AgentsOptions.DiscoveryOptions { CacheDuration = duration } });

    /// <summary>A cache whose services are configured further by <paramref name="configureServices"/> (e.g. to add a distributed cache).</summary>
    public static KnowledgeDiscoveryCache Create(AgentsOptions? options, Action<IServiceCollection>? configureServices) {
        var services = new ServiceCollection();
        configureServices?.Invoke(services);
        services.AddHybridCache();
        var provider = services.BuildServiceProvider();
        return new KnowledgeDiscoveryCache(provider.GetRequiredService<HybridCache>(), Options.Create(options ?? new AgentsOptions()));
    }

    /// <summary>A cache that shares <paramref name="distributedCache"/> as its L2, as the instances of a farm do.</summary>
    public static KnowledgeDiscoveryCache Create(AgentsOptions? options, IDistributedCache distributedCache) =>
        Create(options, services => services.AddSingleton(distributedCache));

    /// <summary>
    /// A distributed cache in memory that <see cref="HybridCache"/> uses as its L2; it ignores a plain <see cref="MemoryDistributedCache"/>,
    /// as redundant with its local cache.
    /// </summary>
    public sealed class DistributedCache : IDistributedCache
    {
        private readonly MemoryDistributedCache _inner = new(Options.Create(new MemoryDistributedCacheOptions()));
        private readonly TaskCompletionSource _written = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Completes once an entry is written; <see cref="HybridCache"/> writes to its L2 in the background, after handing out the value.
        /// </summary>
        public Task Written => _written.Task;

        public byte[]? Get(string key) => _inner.Get(key);
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => _inner.GetAsync(key, token);
        public void Refresh(string key) => _inner.Refresh(key);
        public Task RefreshAsync(string key, CancellationToken token = default) => _inner.RefreshAsync(key, token);
        public void Remove(string key) => _inner.Remove(key);
        public Task RemoveAsync(string key, CancellationToken token = default) => _inner.RemoveAsync(key, token);
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) {
            _inner.Set(key, value, options);
            _written.TrySetResult();
        }

        public async Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) {
            await _inner.SetAsync(key, value, options, token);
            _written.TrySetResult();
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace HCore.Cache.Impl
{
    public class MemoryScopedCacheImpl : IMemoryScopedCache
    {
        private readonly static ConcurrentDictionary<string, ConcurrentDictionary<string, MemoryScopedCacheWrapperModel>> _inMemoryComponentCacheByKey = new ConcurrentDictionary<string, ConcurrentDictionary<string, MemoryScopedCacheWrapperModel>>();

        private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, MemoryScopedCacheWrapperModel>> _outOfMemoryComponentCacheByKey = new ConcurrentDictionary<string, ConcurrentDictionary<string, MemoryScopedCacheWrapperModel>>();

        private static readonly TimeSpan ExpiredEntriesRemovalInterval = TimeSpan.FromMinutes(1);

        /// <summary>The longest an entry of the static cache lives, whatever expiration the caller gives.</summary>
        private static readonly TimeSpan MaximumExpiration = TimeSpan.FromHours(24);

        private static long _lastExpiredEntriesRemovalTicks;

        private readonly TimeProvider _timeProvider;

        public MemoryScopedCacheImpl()
            : this(TimeProvider.System)
        {
        }

        internal MemoryScopedCacheImpl(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider;
        }

        private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

        /// <summary>The number of entries of the static cache of that developer, tenant and draft state (tests).</summary>
        internal static int CountInMemoryEntries(long developerUuid, long tenantUuid, bool isDraft)
        {
            return _inMemoryComponentCacheByKey.TryGetValue(GetComponentKey(developerUuid, tenantUuid, isDraft), out var cacheByKey) ? cacheByKey.Count : 0;
        }

        public async Task<TData> GetOrSetAsync<TData>(SemaphoreSlim semaphoreSlim, long developerUuid, long tenantUuid, bool isDraft, string key, double expirationInSeconds, Func<Task<TData>> typedFunc, int? version = null) where TData : class
        {
            return await GetOrSetAsync(semaphoreSlim, developerUuid, tenantUuid, isDraft, key, inMemoryCache: true, expirationInSeconds, typedFunc, version).ConfigureAwait(false);
        }

        public async Task<TData> GetOrSetAsync<TData>(SemaphoreSlim semaphoreSlim, long developerUuid, long tenantUuid, bool isDraft, string key, bool inMemoryCache, double expirationInSeconds, Func<Task<TData>> setFunc, int? version = null) where TData : class
        {
            if (semaphoreSlim == null)
            {
                throw new ArgumentNullException(nameof(semaphoreSlim));
            }

            if (string.IsNullOrEmpty(key))
            {
                return default;
            }

            TData data;

            if (inMemoryCache)
            {
                // Static / long lived cache (in memory)
                data = await GetCacheWrapperDataAsync(
                    semaphoreSlim,
                    _inMemoryComponentCacheByKey,
                    developerUuid,
                    tenantUuid,
                    isDraft,
                    key,
                    key => GetInMemoryScopedCacheWrapperModel(developerUuid, tenantUuid, isDraft, key, expirationInSeconds),
                    setFunc,
                    version,
                    expirationInSeconds).ConfigureAwait(false);

                RemoveExpiredEntries();
            }
            else
            {
                // Request / scoped cache (out of memory)
                data = await GetCacheWrapperDataAsync(
                    semaphoreSlim,
                    _outOfMemoryComponentCacheByKey,
                    developerUuid,
                    tenantUuid,
                    isDraft,
                    key,
                    key => GetOutMemoryScopedCacheWrapperModel(developerUuid, tenantUuid, isDraft, key),
                    setFunc,
                    version,
                    expirationInSeconds: null).ConfigureAwait(false);
            }

            return data;
        }

        private async Task<TData> GetCacheWrapperDataAsync<TData>(
            SemaphoreSlim semaphoreSlim,
            ConcurrentDictionary<string, ConcurrentDictionary<string, MemoryScopedCacheWrapperModel>> componentCacheByKey,
            long developerUuid,
            long tenantUuid,
            bool isDraft,
            string key,
            Func<string, MemoryScopedCacheWrapperModel> cacheWrapperFunc,
            Func<Task<TData>> setFunc,
            int? version,
            double? expirationInSeconds) where TData : class
        {
            var memoryScopedCacheWrapperModel = cacheWrapperFunc(key);

            if (memoryScopedCacheWrapperModel != null)
            {
                if (version != null)
                {
                    var existingVersion = memoryScopedCacheWrapperModel.Version;

                    if (existingVersion != null && existingVersion.Value >= version.Value)
                    {
                        // the existing version is equal or newer than the requested value
                        // take existing record

                        return memoryScopedCacheWrapperModel.Data as TData;
                    }

                    // otherwise refresh the cache
                }
                else
                {
                    // no version requirement at all

                    return memoryScopedCacheWrapperModel.Data as TData;
                }
            }

            await semaphoreSlim.WaitAsync().ConfigureAwait(false);

            try
            {
                memoryScopedCacheWrapperModel = cacheWrapperFunc(key);

                if (memoryScopedCacheWrapperModel != null)
                {
                    if (version != null)
                    {
                        var existingVersion = memoryScopedCacheWrapperModel.Version;

                        if (existingVersion != null && existingVersion.Value >= version.Value)
                        {
                            // the existing version is equal or newer than the requested value
                            // take existing record

                            return memoryScopedCacheWrapperModel.Data as TData;
                        }

                        // otherwise refresh the cache
                    }
                    else
                    {
                        // no version requirement at all

                        return memoryScopedCacheWrapperModel.Data as TData;
                    }
                }

                if (setFunc == null)
                {
                    return default;
                }

                var data = await setFunc().ConfigureAwait(false);

                var componentKey = GetComponentKey(developerUuid, tenantUuid, isDraft);

                if (!componentCacheByKey.TryGetValue(componentKey, out var memoryScopedCacheWrapperModelByKey))
                {
                    memoryScopedCacheWrapperModelByKey = new ConcurrentDictionary<string, MemoryScopedCacheWrapperModel>();
                }

                var createdAt = UtcNow;

                memoryScopedCacheWrapperModel = new MemoryScopedCacheWrapperModel
                {
                    Data = data,
                    Version = version,
                    CreatedAt = createdAt,
                    ExpiresAt = expirationInSeconds.HasValue ? createdAt + GetExpiration(expirationInSeconds.Value) : null
                };

                memoryScopedCacheWrapperModelByKey.AddOrUpdate(
                    key,
                    memoryScopedCacheWrapperModel,
                    (key, oldValue) => memoryScopedCacheWrapperModel);

                componentCacheByKey.AddOrUpdate(
                    componentKey,
                    memoryScopedCacheWrapperModelByKey,
                    (key, oldValue) => memoryScopedCacheWrapperModelByKey);

                return data;
            }
            catch (Exception)
            {
                throw;
            }
            finally
            {
                semaphoreSlim.Release();
            }
        }

        /// <summary>
        /// Removes the expired entries of the static cache, of every developer, tenant and draft state, at most once per
        /// <see cref="ExpiredEntriesRemovalInterval"/>. A read ignores an expired entry, but without this it stays referenced
        /// until its key is written again, and keys that change (a registry generation, a user group combination) never
        /// are: the process kept every one of them until it ended. A newer entry written under the same key is not removed.
        /// </summary>
        private void RemoveExpiredEntries()
        {
            var now = UtcNow;
            var lastRemovalTicks = Interlocked.Read(ref _lastExpiredEntriesRemovalTicks);
            var sinceLastRemoval = now - new DateTime(lastRemovalTicks, DateTimeKind.Utc);

            // a clock that went back (another time provider) removes at once
            if (sinceLastRemoval >= TimeSpan.Zero && sinceLastRemoval < ExpiredEntriesRemovalInterval)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _lastExpiredEntriesRemovalTicks, now.Ticks, lastRemovalTicks) != lastRemovalTicks)
            {
                return;
            }

            foreach (var componentCache in _inMemoryComponentCacheByKey)
            {
                foreach (var entry in componentCache.Value)
                {
                    if (entry.Value.ExpiresAt <= now)
                    {
                        componentCache.Value.TryRemove(entry);
                    }
                }

                if (componentCache.Value.IsEmpty)
                {
                    _inMemoryComponentCacheByKey.TryRemove(componentCache);
                }
            }
        }

        private static TimeSpan GetExpiration(double expirationInSeconds)
        {
            return expirationInSeconds >= MaximumExpiration.TotalSeconds ? MaximumExpiration : TimeSpan.FromSeconds(expirationInSeconds);
        }

        private static string GetComponentKey(long developerUuid, long tenantUuid, bool isDraft)
        {
            return $"{developerUuid}_{tenantUuid}_{isDraft}";
        }

        private MemoryScopedCacheWrapperModel GetInMemoryScopedCacheWrapperModel(long developerUuid, long tenantUuid, bool isDraft, string key, double expirationInSeconds)
        {
            var componentKey = GetComponentKey(developerUuid, tenantUuid, isDraft);

            if (!_inMemoryComponentCacheByKey.TryGetValue(componentKey, out var memoryScopedCacheWrapperModelsByKey))
            {
                return null;
            }

            if (!memoryScopedCacheWrapperModelsByKey.TryGetValue(key, out var memoryScopedCacheWrapperModel))
            {
                return null;
            }

            // we will just cache very short to avoid load peaks, but to still give some kind of "real time" feeling

            if (UtcNow - memoryScopedCacheWrapperModel.CreatedAt > GetExpiration(expirationInSeconds))
            {
                return null;
            }

            return memoryScopedCacheWrapperModel;
        }

        private MemoryScopedCacheWrapperModel GetOutMemoryScopedCacheWrapperModel(long developerUuid, long tenantUuid, bool isDraft, string key)
        {
            var componentKey = GetComponentKey(developerUuid, tenantUuid, isDraft);

            if (!_outOfMemoryComponentCacheByKey.TryGetValue(componentKey, out var memoryScopedCacheWrapperModelsByKey))
            {
                return null;
            }

            if (!memoryScopedCacheWrapperModelsByKey.TryGetValue(key, out var memoryScopedCacheWrapperModel))
            {
                return null;
            }

            return memoryScopedCacheWrapperModel;
        }

        public void Clear(long developerUuid, long tenantUuid, bool isDraft)
        {
            var componentKey = GetComponentKey(developerUuid, tenantUuid, isDraft);

            _inMemoryComponentCacheByKey.TryRemove(componentKey, out var _);
        }

        public void Remove(long developerUuid, long tenantUuid, bool isDraft, string key)
        {
            var componentKey = GetComponentKey(developerUuid, tenantUuid, isDraft);

            if (!_inMemoryComponentCacheByKey.TryGetValue(componentKey, out var cacheByKey))
            {
                return;
            }

            cacheByKey.TryRemove(key, out var _);
        }

        private class MemoryScopedCacheWrapperModel
        {
            public object Data { get; set; }

            public int? Version { get; set; }

            public DateTime CreatedAt { get; set; }

            /// <summary>When the entry of the static cache expires; null in the request / scoped cache.</summary>
            public DateTime? ExpiresAt { get; set; }
        }
    }
}

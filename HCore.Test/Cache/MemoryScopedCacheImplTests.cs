using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HCore.Cache.Impl;
using Xunit;

namespace HCore.Test.Cache
{
    public class MemoryScopedCacheImplTests
    {
        private const string Key = "cache-key";
        private const string OtherKey = "other-cache-key";

        private static readonly Random Random = new Random();

        [Fact]
        public async Task Expired_entries_of_other_tenants_are_removed_by_a_later_write()
        {
            var clock = new ManualTimeProvider(new DateTimeOffset(2101, 1, 1, 0, 0, 0, TimeSpan.Zero));
            var cache = new MemoryScopedCacheImpl(clock);
            var expiredTenantUuid = NewUuid();
            var writingTenantUuid = NewUuid();

            await cache.GetOrSetAsync(new SemaphoreSlim(1), 1, expiredTenantUuid, false, Key, expirationInSeconds: 60, () => Task.FromResult(new object()));
            clock.Advance(TimeSpan.FromMinutes(10));
            await cache.GetOrSetAsync(new SemaphoreSlim(1), 1, writingTenantUuid, false, OtherKey, expirationInSeconds: 60, () => Task.FromResult(new object()));

            MemoryScopedCacheImpl.CountInMemoryEntries(1, expiredTenantUuid, false).Should().Be(0);
        }

        [Fact]
        public async Task Entries_that_have_not_expired_stay_and_are_not_built_again()
        {
            var clock = new ManualTimeProvider(new DateTimeOffset(2201, 1, 1, 0, 0, 0, TimeSpan.Zero));
            var cache = new MemoryScopedCacheImpl(clock);
            var tenantUuid = NewUuid();
            var cached = new object();
            var builds = 0;

            await cache.GetOrSetAsync(new SemaphoreSlim(1), 1, tenantUuid, false, Key, expirationInSeconds: 3600, () => { builds++; return Task.FromResult(cached); });
            clock.Advance(TimeSpan.FromMinutes(10));
            await cache.GetOrSetAsync(new SemaphoreSlim(1), 1, NewUuid(), false, OtherKey, expirationInSeconds: 60, () => Task.FromResult(new object()));
            var result = await cache.GetOrSetAsync(new SemaphoreSlim(1), 1, tenantUuid, false, Key, expirationInSeconds: 3600, () => { builds++; return Task.FromResult(new object()); });

            MemoryScopedCacheImpl.CountInMemoryEntries(1, tenantUuid, false).Should().Be(1);
            result.Should().BeSameAs(cached);
            builds.Should().Be(1);
        }

        [Fact]
        public async Task Entries_expire_after_at_most_a_day_whatever_expiration_is_given()
        {
            var clock = new ManualTimeProvider(new DateTimeOffset(2301, 1, 1, 0, 0, 0, TimeSpan.Zero));
            var cache = new MemoryScopedCacheImpl(clock);
            var tenantUuid = NewUuid();
            var weekInSeconds = TimeSpan.FromDays(7).TotalSeconds;
            var builds = 0;

            await cache.GetOrSetAsync(new SemaphoreSlim(1), 1, tenantUuid, false, Key, weekInSeconds, () => { builds++; return Task.FromResult(new object()); });
            clock.Advance(TimeSpan.FromHours(25));
            await cache.GetOrSetAsync(new SemaphoreSlim(1), 1, NewUuid(), false, OtherKey, expirationInSeconds: 60, () => Task.FromResult(new object()));
            var countAfterRemoval = MemoryScopedCacheImpl.CountInMemoryEntries(1, tenantUuid, false);
            await cache.GetOrSetAsync(new SemaphoreSlim(1), 1, tenantUuid, false, Key, weekInSeconds, () => { builds++; return Task.FromResult(new object()); });

            countAfterRemoval.Should().Be(0);
            builds.Should().Be(2);
        }

        private static long NewUuid()
        {
            return Random.NextInt64(1, long.MaxValue);
        }

        private class ManualTimeProvider : TimeProvider
        {
            // a fixed start per test: the time of the last removal is static, shared by every instance
            private DateTimeOffset _now;

            public ManualTimeProvider(DateTimeOffset start) => _now = start;

            public override DateTimeOffset GetUtcNow() => _now;

            public void Advance(TimeSpan timeSpan) => _now += timeSpan;
        }
    }
}

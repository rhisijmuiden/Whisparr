using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.MetadataSource.Cache
{
    public interface IMetadataResponseCache
    {
        T Get<T>(string area, string key, Func<T> factory)
            where T : class;
        void Invalidate(string area, string key);
        void Clear();
        MetadataCacheStatistics GetStatistics();
    }

    public class MetadataCacheStatistics
    {
        public bool Enabled { get; set; }
        public int LifetimeMinutes { get; set; }
        public int Entries { get; set; }
        public int MaxEntries { get; set; }
        public long Hits { get; set; }
        public long Misses { get; set; }
        public double HitRate { get; set; }
    }

    /// <summary>
    /// Keeps responses from ThePornDB (through the Whisparr metadata API or directly) and StashDB in memory,
    /// so browsing, searching and importing do not ask the same question over and over.
    /// Failed calls are never cached, and the lifetime is configurable (0 turns the cache off).
    /// </summary>
    public class MetadataResponseCache : IMetadataResponseCache
    {
        public const int MaxEntries = 2000;

        private readonly ConcurrentDictionary<string, Entry> _entries = new ConcurrentDictionary<string, Entry>();
        private readonly ConcurrentDictionary<string, object> _locks = new ConcurrentDictionary<string, object>();
        private readonly IConfigService _configService;

        private long _hits;
        private long _misses;

        public MetadataResponseCache(IConfigService configService)
        {
            _configService = configService;
        }

        public T Get<T>(string area, string key, Func<T> factory)
            where T : class
        {
            var lifetime = GetLifetime();

            if (lifetime <= TimeSpan.Zero)
            {
                return factory();
            }

            var cacheKey = BuildKey(area, key);

            if (TryGetValid(cacheKey, out T cached))
            {
                Interlocked.Increment(ref _hits);
                return cached;
            }

            // One caller fetches, parallel callers for the same key wait for that result instead of all calling the API.
            var gate = _locks.GetOrAdd(cacheKey, _ => new object());

            lock (gate)
            {
                if (TryGetValid(cacheKey, out cached))
                {
                    Interlocked.Increment(ref _hits);
                    return cached;
                }

                Interlocked.Increment(ref _misses);

                var value = factory();

                if (value != null)
                {
                    EvictIfFull();
                    _entries[cacheKey] = new Entry(value, DateTime.UtcNow.Add(lifetime));
                }

                return value;
            }
        }

        public void Invalidate(string area, string key)
        {
            Remove(BuildKey(area, key));
        }

        private void Remove(string cacheKey)
        {
            _entries.TryRemove(cacheKey, out _);
            _locks.TryRemove(cacheKey, out _);
        }

        public void Clear()
        {
            _entries.Clear();
            _locks.Clear();
            Interlocked.Exchange(ref _hits, 0);
            Interlocked.Exchange(ref _misses, 0);
        }

        public MetadataCacheStatistics GetStatistics()
        {
            var now = DateTime.UtcNow;
            var hits = Interlocked.Read(ref _hits);
            var misses = Interlocked.Read(ref _misses);
            var lifetime = GetLifetime();

            return new MetadataCacheStatistics
            {
                Enabled = lifetime > TimeSpan.Zero,
                LifetimeMinutes = (int)lifetime.TotalMinutes,
                Entries = _entries.Count(e => e.Value.Expires > now),
                MaxEntries = MaxEntries,
                Hits = hits,
                Misses = misses,
                HitRate = hits + misses == 0 ? 0 : Math.Round(hits * 100.0 / (hits + misses), 1)
            };
        }

        private bool TryGetValid<T>(string cacheKey, out T value)
            where T : class
        {
            value = null;

            if (!_entries.TryGetValue(cacheKey, out var entry))
            {
                return false;
            }

            if (entry.Expires <= DateTime.UtcNow)
            {
                Remove(cacheKey);
                return false;
            }

            value = entry.Value as T;

            return value != null;
        }

        private void EvictIfFull()
        {
            if (_entries.Count < MaxEntries && _locks.Count < MaxEntries * 2)
            {
                return;
            }

            var now = DateTime.UtcNow;

            foreach (var expired in _entries.Where(e => e.Value.Expires <= now).Select(e => e.Key).ToList())
            {
                Remove(expired);
            }

            // Lock objects of keys that never got a value (failed calls) are dropped too, so the map cannot grow forever.
            foreach (var orphan in _locks.Keys.Where(k => !_entries.ContainsKey(k)).ToList())
            {
                _locks.TryRemove(orphan, out _);
            }

            if (_entries.Count < MaxEntries)
            {
                return;
            }

            // Still full: drop the oldest quarter (the ones closest to expiring).
            foreach (var oldest in _entries.OrderBy(e => e.Value.Expires).Take(MaxEntries / 4).Select(e => e.Key).ToList())
            {
                Remove(oldest);
            }
        }

        private TimeSpan GetLifetime()
        {
            var minutes = _configService.MetadataCacheMinutes;

            return TimeSpan.FromMinutes(Math.Clamp(minutes, 0, 7 * 24 * 60));
        }

        private static string BuildKey(string area, string key)
        {
            var normalized = key?.Trim().ToLowerInvariant() ?? string.Empty;

            // Search terms come from users, keep keys short so a huge term cannot bloat memory.
            if (normalized.Length > 200)
            {
                var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized));
                normalized = Convert.ToHexString(hash);
            }

            return $"{area}:{normalized}";
        }

        private sealed class Entry
        {
            public Entry(object value, DateTime expires)
            {
                Value = value;
                Expires = expires;
            }

            public object Value { get; }
            public DateTime Expires { get; }
        }
    }
}

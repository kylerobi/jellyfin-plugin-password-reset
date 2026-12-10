namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>Counts recent attempts per key (an IP address) in memory.</summary>
public class Throttle
{
    private readonly Dictionary<string, List<DateTime>> _recent = new();
    private readonly object _lock = new();

    /// <summary>Records an attempt. Returns false if the key already had <paramref name="perHour"/> in the last hour.</summary>
    public bool TryCount(string key, int perHour)
    {
        if (perHour <= 0)
        {
            return true;
        }

        var now = DateTime.UtcNow;
        lock (_lock)
        {
            if (_recent.Count > 5000)
            {
                foreach (var k in _recent.Where(x => x.Value.All(t => now - t > TimeSpan.FromHours(1))).Select(x => x.Key).ToList())
                {
                    _recent.Remove(k);
                }
            }

            if (!_recent.TryGetValue(key, out var times))
            {
                times = new List<DateTime>();
                _recent[key] = times;
            }

            times.RemoveAll(t => now - t > TimeSpan.FromHours(1));
            if (times.Count >= perHour)
            {
                return false;
            }

            times.Add(now);
            return true;
        }
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RunnerTray;

/// <summary>A stored GitHub response, reused when GitHub answers 304 Not Modified.</summary>
public sealed record CachedResponse(string ETag, string Body, string? NextPage);

/// <summary>
/// ETag cache for conditional requests. A conditional request that returns 304 does not count
/// against the GitHub rate limit, so most refreshes are free.
/// Kept in memory and, optionally, on disk so the cache survives restarts.
/// </summary>
public sealed class ResponseCache
{
    private const int MaxEntries = 1000;

    /// <summary>A file on disk not used for this long is deleted at start.</summary>
    public static readonly TimeSpan MaxFileAge = TimeSpan.FromDays(14);

    /// <summary>Most files on disk; the ones used longest ago are deleted at start.</summary>
    public const int MaxFiles = 2000;

    private readonly Dictionary<string, (CachedResponse Value, DateTime Used, DateTime Touched)> _entries = new();
    private readonly object _gate = new();
    private readonly string? _dir;

    /// <param name="dir">Folder for the disk copy, or null for memory only. Old files in it are deleted (<see cref="Prune"/>).</param>
    public ResponseCache(string? dir)
    {
        _dir = dir;
        Prune(DateTime.UtcNow);
    }

    /// <summary>
    /// Deletes the files on disk not used for <see cref="MaxFileAge"/>, then the ones used longest ago until at most
    /// <see cref="MaxFiles"/> are left. A file's write time is when it was last used. Returns how many were deleted.
    /// </summary>
    public int Prune(DateTime utcNow, int maxFiles = MaxFiles)
    {
        if (_dir is null || !Directory.Exists(_dir))
        {
            return 0;
        }

        try
        {
            var files = new DirectoryInfo(_dir).EnumerateFiles().OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            var deleted = 0;
            for (var i = 0; i < files.Count; i++)
            {
                if (i < maxFiles && utcNow - files[i].LastWriteTimeUtc <= MaxFileAge)
                {
                    continue;
                }

                try
                {
                    files[i].Delete();
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // In use or locked: tried again at the next start.
                }
            }

            if (deleted > 0) Log.Info($"Response cache: deleted {deleted} old files.");
            return deleted;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not clean the response cache: {ex.Message}");
            return 0;
        }
    }

    public static string DefaultDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolder.Name, "cache");

    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    public bool TryGet(string key, out CachedResponse value)
    {
        CachedResponse? found = null;
        var touch = false;
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var e))
            {
                touch = now - e.Touched > TimeSpan.FromDays(1); // the file's write time says it is still used
                _entries[key] = (e.Value, now, touch ? now : e.Touched);
                found = e.Value;
            }
        }

        if (found is not null)
        {
            if (touch) Touch(key, now);
            value = found;
            return true;
        }

        var loaded = LoadFromDisk(key);
        if (loaded is not null)
        {
            lock (_gate) _entries[key] = (loaded, now, now);
            Touch(key, now);
            value = loaded;
            return true;
        }

        value = null!;
        return false;
    }

    public void Put(string key, CachedResponse value)
    {
        lock (_gate)
        {
            _entries[key] = (value, DateTime.UtcNow, DateTime.UtcNow);
            if (_entries.Count > MaxEntries)
            {
                foreach (var old in _entries.OrderBy(e => e.Value.Used).Take(_entries.Count - MaxEntries).Select(e => e.Key).ToList())
                {
                    _entries.Remove(old);
                }
            }
        }

        SaveToDisk(key, value);
    }

    /// <summary>Forget everything, for example after the user signs in with another account.</summary>
    public void Clear()
    {
        lock (_gate) _entries.Clear();
        if (_dir is not null && Directory.Exists(_dir))
        {
            try
            {
                Directory.Delete(_dir, recursive: true);
            }
            catch (IOException ex)
            {
                Log.Warn($"Could not clear the response cache: {ex.Message}");
            }
        }
    }

    private string? FileFor(string key)
    {
        if (_dir is null) return null;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];
        return Path.Combine(_dir, hash + ".json");
    }

    /// <summary>Marks the file of <paramref name="key"/> as used now, so <see cref="Prune"/> keeps it.</summary>
    private void Touch(string key, DateTime utcNow)
    {
        var file = FileFor(key);
        if (file is null) return;
        try
        {
            if (File.Exists(file)) File.SetLastWriteTimeUtc(file, utcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only the age of the file; it is rewritten at the next change.
        }
    }

    private CachedResponse? LoadFromDisk(string key)
    {
        var file = FileFor(key);
        if (file is null || !File.Exists(file)) return null;
        try
        {
            return JsonSerializer.Deserialize<CachedResponse>(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged cache file is simply ignored; the next request rewrites it.
            return null;
        }
    }

    private void SaveToDisk(string key, CachedResponse value)
    {
        var file = FileFor(key);
        if (file is null) return;
        try
        {
            Directory.CreateDirectory(_dir!);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value));
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not write the response cache: {ex.Message}");
        }
    }
}

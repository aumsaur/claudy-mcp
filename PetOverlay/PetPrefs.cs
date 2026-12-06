using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PetOverlay;

// What the user picked for one project's pet, so it outlives the process - every
// Claude session spawns its own short-lived pet, so anything held only in memory
// is gone by the next session.
public sealed class PetPrefEntry
{
    public string? Name { get; set; }
    public string? Skin { get; set; }

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Skin);
}

// Per-folder pet settings (name tag + skin) in %APPDATA%\Claudy\prefs.json, keyed by
// the session's cwd - the root folder Claude Code was started in, which index.js
// passes as --session-cwd - so each project keeps its own pet. Deliberately not a
// file inside the project itself: that would show up untracked in every repo.
//
// Replaces names.json (name only, string values). That file is read once as a
// fallback while prefs.json doesn't exist yet and folded in on the first write;
// its schema is never reused, so an old-format value can't fail to parse and get
// wiped as "empty".
//
// Nothing here throws, but failures are logged to prefs.log beside the store rather
// than swallowed: a silent catch is what made "the name doesn't persist" impossible
// to diagnose after the fact.
public static class PetPrefs
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Claudy");
    private static readonly string FilePath = Path.Combine(Dir, "prefs.json");
    private static readonly string LegacyNamesPath = Path.Combine(Dir, "names.json");
    private static readonly string LogPath = Path.Combine(Dir, "prefs.log");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static PetPrefEntry Load(string sessionKey)
    {
        var key = Normalize(sessionKey);
        if (key is null) return new PetPrefEntry();

        var map = ReadMap();
        return map is not null && map.TryGetValue(key, out var entry) && entry is not null
            ? entry
            : new PetPrefEntry();
    }

    // null/blank clears the override, so the folder-derived default comes back.
    public static void SaveName(string sessionKey, string? name) =>
        Update(sessionKey, e => e.Name = string.IsNullOrWhiteSpace(name) ? null : name);

    // null clears the override, so the base skin comes back.
    public static void SaveSkin(string sessionKey, string? skin) =>
        Update(sessionKey, e => e.Skin = string.IsNullOrWhiteSpace(skin) ? null : skin);

    private static void Update(string sessionKey, Action<PetPrefEntry> change)
    {
        // Launched without --session-cwd there's nothing stable to key on, so the
        // change stays in-memory for that run rather than being written under a
        // bogus key.
        var key = Normalize(sessionKey);
        if (key is null) return;

        var map = ReadMap();
        if (map is null) return; // unreadable right now: writing would clobber other projects' entries

        if (!map.TryGetValue(key, out var entry) || entry is null) entry = new PetPrefEntry();
        change(entry);
        if (entry.IsEmpty) map.Remove(key);
        else map[key] = entry;

        WriteMap(map);
    }

    private static string? Normalize(string sessionKey)
    {
        if (string.IsNullOrWhiteSpace(sessionKey)) return null;
        return sessionKey.Trim()
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToLowerInvariant();
    }

    // Returns null only when the file exists but can't be read right now (e.g.
    // another pet is mid-replace) - callers must not write in that case. A file
    // that reads fine but isn't valid JSON is set aside and treated as empty, so
    // one bad write can't disable saving for good.
    private static Dictionary<string, PetPrefEntry>? ReadMap()
    {
        if (!File.Exists(FilePath)) return ReadLegacyNames();

        string text;
        try
        {
            text = WithRetry(() => File.ReadAllText(FilePath));
        }
        catch (Exception ex)
        {
            Log($"read {FilePath} failed", ex);
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, PetPrefEntry>>(text, JsonOptions)
                ?? new Dictionary<string, PetPrefEntry>();
        }
        catch (JsonException ex)
        {
            var aside = FilePath + $".bad-{DateTime.Now:yyyyMMdd-HHmmss}";
            Log($"{FilePath} is not valid JSON, moving it to {aside}", ex);
            try { File.Move(FilePath, aside); } catch (Exception moveEx) { Log("set-aside failed", moveEx); return null; }
            return new Dictionary<string, PetPrefEntry>();
        }
    }

    private static Dictionary<string, PetPrefEntry> ReadLegacyNames()
    {
        var map = new Dictionary<string, PetPrefEntry>();
        try
        {
            if (!File.Exists(LegacyNamesPath)) return map;
            var names = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(LegacyNamesPath));
            if (names is null) return map;
            foreach (var (key, name) in names)
            {
                if (!string.IsNullOrWhiteSpace(name)) map[key] = new PetPrefEntry { Name = name };
            }
        }
        catch (Exception ex)
        {
            Log($"reading legacy {LegacyNamesPath} failed", ex);
        }
        return map;
    }

    // Write-then-rename so a reader never sees a half-written file, which would
    // otherwise parse as garbage and cost every other project its entry.
    private static void WriteMap(Dictionary<string, PetPrefEntry> map)
    {
        var temp = FilePath + $".{Environment.ProcessId}.tmp";
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(temp, JsonSerializer.Serialize(map, JsonOptions));
            WithRetry(() =>
            {
                File.Move(temp, FilePath, overwrite: true);
                return true;
            });
        }
        catch (Exception ex)
        {
            Log($"write {FilePath} failed", ex);
            try { File.Delete(temp); } catch { /* best effort */ }
        }
    }

    // Several pets can share the file; a sharing violation while another one is
    // reading or replacing it clears up within milliseconds.
    private static T WithRetry<T>(Func<T> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(40 * attempt);
            }
            catch (UnauthorizedAccessException) when (attempt < 4)
            {
                Thread.Sleep(40 * attempt);
            }
        }
    }

    private static void Log(string what, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [pid {Environment.ProcessId}] {what}: {ex}\n\n");
        }
        catch
        {
            // nowhere left to report it
        }
    }
}

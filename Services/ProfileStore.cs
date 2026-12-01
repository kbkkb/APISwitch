using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using APISwitch.Models;

namespace APISwitch.Services;

public static class ProfileStore
{
    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    static readonly object IoLock = new();

    public static List<Profile> Load()
    {
        lock (IoLock)
        {
            var list = new List<Profile>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var profilesDir = AgPaths.ProfilesDir;
            if (!Directory.Exists(profilesDir))
                return list;

            foreach (var f in Directory.GetFiles(profilesDir, "*.json"))
            {
                try
                {
                    var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(f));
                    if (p == null) continue;
                    var key = !string.IsNullOrWhiteSpace(p.Email) ? p.Email : p.Name;
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        if (seen.Contains(key)) continue;
                        seen.Add(key);
                    }
                    p.FilePath = f;
                    list.Add(p);
                }
                catch { }
            }

            if (File.Exists(OrderFile))
            {
                try
                {
                    var order = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(OrderFile));
                    if (order != null && order.Count > 0)
                    {
                        var map = order.Select((k, idx) => (k, idx)).ToDictionary(x => x.k, x => x.idx, StringComparer.OrdinalIgnoreCase);
                        return list.OrderBy(p =>
                        {
                            var key = !string.IsNullOrEmpty(p.Email) ? p.Email : p.Name;
                            return map.TryGetValue(key, out var idx) ? idx : 99999;
                        }).ThenByDescending(p => p.CapturedAtUtc).ToList();
                    }
                }
                catch { }
            }
            return list.OrderByDescending(p => p.CapturedAtUtc).ToList();
        }
    }

    static string OrderFile => Path.Combine(AgPaths.AppData, "APISwitch", "antigravity-order.json");

    public static void SaveOrder(IEnumerable<Profile> profiles)
    {
        lock (IoLock)
        {
            try
            {
                var keys = profiles.Select(p => !string.IsNullOrEmpty(p.Email) ? p.Email : p.Name).Where(e => !string.IsNullOrEmpty(e)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var dir = Path.GetDirectoryName(OrderFile);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmpPath = OrderFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(tmpPath, JsonSerializer.Serialize(keys, JsonOpts));
                    File.Move(tmpPath, OrderFile, overwrite: true);
                }
                finally
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                }
            }
            catch { }
        }
    }

    public static void Save(Profile p)
    {
        lock (IoLock)
        {
            var dir = AgPaths.ProfilesDir;
            Directory.CreateDirectory(dir);
            var slug = Sanitize(string.IsNullOrEmpty(p.Email) ? p.Name : p.Email);
            if (string.IsNullOrEmpty(slug)) slug = "account-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            var path = Path.Combine(dir, slug + ".json");
            var tmpPath = Path.Combine(dir, $"{slug}.{Guid.NewGuid():N}.tmp");
            p.FilePath = path;
            var payload = JsonSerializer.Serialize(p, JsonOpts);
            try
            {
                File.WriteAllText(tmpPath, payload);
                File.Move(tmpPath, path, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            }
        }
    }

    public static void Delete(Profile p)
    {
        lock (IoLock)
        {
            if (!string.IsNullOrEmpty(p.FilePath) && File.Exists(p.FilePath))
                File.Delete(p.FilePath);
        }
    }

    static string Sanitize(string s) =>
        new(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
}

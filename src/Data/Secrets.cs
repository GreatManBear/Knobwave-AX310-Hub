using System.Security.Cryptography;
using System.Text.Json;
namespace AX310Hub.Data;

/// API keys, encrypted by Windows for this user account (DPAPI).
public static class Secrets
{
    static readonly string FilePath = Path.Combine(Config.Dir, "secrets.bin"); static readonly object gate = new(); static Dictionary<string, string>? all;
    static Dictionary<string, string> All { get { if (all is null) try { all = JsonSerializer.Deserialize<Dictionary<string, string>>(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser)); } catch (FileNotFoundException) { } catch (Exception e) { Log.Write("secrets: " + e.Message); } return all ??= []; } }
    /// Tests point the hub at a stand-in server through AX310_HA so they never touch the real keys.
    public static string Get(string k) { if (k.StartsWith("ha.") && Environment.GetEnvironmentVariable("AX310_HA") is { } t) return k == "ha.url" ? t : "test-token"; lock (gate) return All.GetValueOrDefault(k, ""); }
    public static void Set(params (string Key, string Value)[] items)
    {
        lock (gate)
        {
            foreach (var (k, v) in items) if (v == "") All.Remove(k); else All[k] = v;
            File.WriteAllBytes(FilePath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(All), null, DataProtectionScope.CurrentUser));
        }
    }
}

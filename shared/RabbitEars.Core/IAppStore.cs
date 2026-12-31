namespace RabbitEars.Core;

/// <summary>
/// What the app keeps on the device between launches: plain values, and secrets kept in the
/// system's credential store. Setting null forgets a key.
/// </summary>
public interface IAppStore
{
    string? Get(string key);

    void Set(string key, string? value);

    string? GetSecret(string key);

    void SetSecret(string key, string? value);

    /// <summary>Forgets every value and secret, as Troubleshooting's Reset does.</summary>
    void Clear();
}

/// <summary>A store that keeps nothing past the process, for tests and for a store that cannot open.</summary>
public sealed class MemoryStore : IAppStore
{
    private readonly Dictionary<string, string> values = [];
    private readonly Dictionary<string, string> secrets = [];

    public string? Get(string key) => values.GetValueOrDefault(key);

    public void Set(string key, string? value) => Put(values, key, value);

    public string? GetSecret(string key) => secrets.GetValueOrDefault(key);

    public void SetSecret(string key, string? value) => Put(secrets, key, value);

    public void Clear()
    {
        values.Clear();
        secrets.Clear();
    }

    private static void Put(Dictionary<string, string> map, string key, string? value)
    {
        if (value is null) map.Remove(key);
        else map[key] = value;
    }
}

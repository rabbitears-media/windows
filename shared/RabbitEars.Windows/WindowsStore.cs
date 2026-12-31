using RabbitEars.Core;
using Windows.Security.Credentials;
using Windows.Storage;

namespace RabbitEars.Windows;

/// <summary>Plain values in the package's local settings, secrets in the user's credential locker.</summary>
public sealed class WindowsStore : IAppStore
{
    private const string Resource = "Rabbit Ears";
    private readonly ApplicationDataContainer settings = ApplicationData.Current.LocalSettings;
    private readonly PasswordVault vault = new();

    public string? Get(string key) => settings.Values.TryGetValue(key, out var value) ? value as string : null;

    public void Set(string key, string? value)
    {
        if (value is null) settings.Values.Remove(key);
        else settings.Values[key] = value;
    }

    public string? GetSecret(string key)
    {
        try
        {
            var credential = vault.Retrieve(Resource, key);
            credential.RetrievePassword();
            return credential.Password;
        }
        catch (Exception e) when (e.HResult == ElementNotFound)
        {
            return null;
        }
    }

    public void SetSecret(string key, string? value)
    {
        if (GetSecret(key) is not null) vault.Remove(vault.Retrieve(Resource, key));
        if (value is not null) vault.Add(new PasswordCredential(Resource, key, value));
    }

    public void Clear()
    {
        settings.Values.Clear();
        foreach (var credential in Secrets()) vault.Remove(credential);
    }

    // FindAllByResource throws ElementNotFound, rather than answering none, when nothing is stored.
    private IReadOnlyList<PasswordCredential> Secrets()
    {
        try
        {
            return vault.FindAllByResource(Resource);
        }
        catch (Exception e) when (e.HResult == ElementNotFound)
        {
            return [];
        }
    }

    // HRESULT_FROM_WIN32(ERROR_NOT_FOUND), what Retrieve throws for a key never stored.
    private const int ElementNotFound = unchecked((int)0x80070490);
}

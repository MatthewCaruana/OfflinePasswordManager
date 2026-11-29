using OfflinePasswordManager.Application;
using OfflinePasswordManager.Domain;

namespace OfflinePasswordManager.Services;

public sealed class VaultService(IEncryptedVaultRepository repository) : IVaultService
{
    private Vault? _vault;
    private string? _masterPassword;

    public bool VaultExists => repository.Exists;
    public bool IsUnlocked => _vault is not null;

    public async Task CreateAsync(string masterPassword, CancellationToken cancellationToken = default)
    {
        ValidateMasterPassword(masterPassword);
        if (repository.Exists)
            throw new InvalidOperationException("A vault already exists.");

        _vault = new Vault();
        _masterPassword = masterPassword;
        await PersistAsync(cancellationToken);
    }

    public async Task UnlockAsync(string masterPassword, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(masterPassword))
            throw new ArgumentException("Enter the master password.", nameof(masterPassword));

        _vault = await repository.LoadAsync(masterPassword, cancellationToken);
        _masterPassword = masterPassword;
    }

    public IReadOnlyList<CredentialEntry> GetEntries(string? search = null)
    {
        EnsureUnlocked();
        IEnumerable<CredentialEntry> entries = _vault!.Entries;
        if (!string.IsNullOrWhiteSpace(search))
        {
            entries = entries.Where(e => e.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                || e.Username.Contains(search, StringComparison.OrdinalIgnoreCase)
                || e.Website.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        return entries.OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase).Select(e => e.Copy()).ToList();
    }

    public async Task SaveEntryAsync(CredentialEntry entry, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.Title))
            throw new ArgumentException("A title is required.", nameof(entry));
        if (string.IsNullOrEmpty(entry.Password))
            throw new ArgumentException("A password is required.", nameof(entry));

        var saved = entry.Copy();
        saved.Title = saved.Title.Trim();
        saved.Username = saved.Username.Trim();
        saved.Website = saved.Website.Trim();
        saved.UpdatedAtUtc = DateTimeOffset.UtcNow;
        var index = _vault!.Entries.FindIndex(e => e.Id == saved.Id);
        if (index >= 0) _vault.Entries[index] = saved;
        else _vault.Entries.Add(saved);
        await PersistAsync(cancellationToken);
    }

    public async Task DeleteEntryAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        _vault!.Entries.RemoveAll(e => e.Id == id);
        await PersistAsync(cancellationToken);
    }

    public void Lock()
    {
        _vault = null;
        _masterPassword = null;
    }

    private Task PersistAsync(CancellationToken cancellationToken) =>
        repository.SaveAsync(_vault!, _masterPassword!, cancellationToken);

    private void EnsureUnlocked()
    {
        if (_vault is null || _masterPassword is null) throw new VaultLockedException();
    }

    private static void ValidateMasterPassword(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 12)
            throw new ArgumentException("Use a master password of at least 12 characters.", nameof(value));
    }
}

using OfflinePasswordManager.Domain;

namespace OfflinePasswordManager.Application;

public interface IVaultService
{
    bool VaultExists { get; }
    bool IsUnlocked { get; }
    Task CreateAsync(string masterPassword, CancellationToken cancellationToken = default);
    Task UnlockAsync(string masterPassword, CancellationToken cancellationToken = default);
    IReadOnlyList<CredentialEntry> GetEntries(string? search = null);
    Task SaveEntryAsync(CredentialEntry entry, CancellationToken cancellationToken = default);
    Task DeleteEntryAsync(Guid id, CancellationToken cancellationToken = default);
    void Lock();
}

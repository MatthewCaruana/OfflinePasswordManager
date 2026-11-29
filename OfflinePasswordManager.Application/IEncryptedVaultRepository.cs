using OfflinePasswordManager.Domain;

namespace OfflinePasswordManager.Application;

public interface IEncryptedVaultRepository
{
    bool Exists { get; }
    Task<Vault> LoadAsync(string masterPassword, CancellationToken cancellationToken = default);
    Task SaveAsync(Vault vault, string masterPassword, CancellationToken cancellationToken = default);
}

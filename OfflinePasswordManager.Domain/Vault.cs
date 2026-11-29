namespace OfflinePasswordManager.Domain;

public sealed class Vault
{
    public int SchemaVersion { get; set; } = 1;
    public List<CredentialEntry> Entries { get; set; } = [];
}

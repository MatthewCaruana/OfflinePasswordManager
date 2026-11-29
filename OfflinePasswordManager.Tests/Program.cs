using OfflinePasswordManager.Application;
using OfflinePasswordManager.Data;
using OfflinePasswordManager.Domain;
using OfflinePasswordManager.Services;

string directory = Path.Combine(Path.GetTempPath(), "opm-tests-" + Guid.NewGuid());
Directory.CreateDirectory(directory);
string path = Path.Combine(directory, "vault.opm");
const string masterPassword = "correct horse battery staple";
try
{
    var service = new VaultService(new EncryptedFileVaultRepository(path));
    await service.CreateAsync(masterPassword);
    await service.SaveEntryAsync(new CredentialEntry { Title = "Example", Username = "alice", Password = "secret" });
    service.Lock();
    Assert(!System.Text.Encoding.UTF8.GetString(await File.ReadAllBytesAsync(path)).Contains("secret"), "Vault leaked plaintext.");
    await service.UnlockAsync(masterPassword);
    Assert(service.GetEntries().Single().Username == "alice", "Round trip failed.");
    service.Lock();
    bool rejected = false;
    try { await service.UnlockAsync("a completely wrong password"); } catch (InvalidMasterPasswordException) { rejected = true; }
    Assert(rejected, "Wrong master password was accepted.");
    await GitHubUpdateChecks.RunAsync();
    Console.WriteLine("All encryption and service checks passed.");
    return 0;
}
finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }

static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

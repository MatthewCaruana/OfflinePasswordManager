using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OfflinePasswordManager.Application;
using OfflinePasswordManager.Domain;

namespace OfflinePasswordManager.Data;

public sealed class EncryptedFileVaultRepository(string filePath) : IEncryptedVaultRepository
{
    private static readonly byte[] Magic = "OPM1"u8.ToArray();
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 600_000;

    public bool Exists => File.Exists(filePath);

    public async Task<Vault> LoadAsync(string masterPassword, CancellationToken cancellationToken = default)
    {
        byte[] file = await File.ReadAllBytesAsync(filePath, cancellationToken);
        if (file.Length < Magic.Length + 4 + SaltSize + NonceSize + TagSize || !file.AsSpan(0, 4).SequenceEqual(Magic))
            throw new InvalidDataException("This is not a supported vault file.");

        int iterations = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4, 4));
        if (iterations is < 100_000 or > 2_000_000) throw new InvalidDataException("Invalid vault key settings.");
        byte[] salt = file.AsSpan(8, SaltSize).ToArray();
        byte[] nonce = file.AsSpan(8 + SaltSize, NonceSize).ToArray();
        byte[] tag = file.AsSpan(8 + SaltSize + NonceSize, TagSize).ToArray();
        byte[] cipherText = file.AsSpan(8 + SaltSize + NonceSize + TagSize).ToArray();
        byte[] plainText = new byte[cipherText.Length];
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(masterPassword, salt, iterations, HashAlgorithmName.SHA256, KeySize);

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipherText, tag, plainText, file.AsSpan(0, 8));
            return JsonSerializer.Deserialize<Vault>(plainText) ?? throw new InvalidDataException("The vault contains no data.");
        }
        catch (CryptographicException)
        {
            throw new InvalidMasterPasswordException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plainText);
        }
    }

    public async Task SaveAsync(Vault vault, string masterPassword, CancellationToken cancellationToken = default)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] plainText = JsonSerializer.SerializeToUtf8Bytes(vault);
        byte[] cipherText = new byte[plainText.Length];
        byte[] tag = new byte[TagSize];
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(masterPassword, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        byte[] header = new byte[8];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), Iterations);

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plainText, cipherText, tag, header);
            byte[] output = [.. header, .. salt, .. nonce, .. tag, .. cipherText];
            string fullPath = Path.GetFullPath(filePath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            string temporaryPath = fullPath + ".tmp";
            await File.WriteAllBytesAsync(temporaryPath, output, cancellationToken);
            File.Move(temporaryPath, fullPath, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plainText);
        }
    }
}

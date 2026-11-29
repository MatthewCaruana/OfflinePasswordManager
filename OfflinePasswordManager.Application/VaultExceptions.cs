namespace OfflinePasswordManager.Application;

public sealed class InvalidMasterPasswordException : Exception
{
    public InvalidMasterPasswordException() : base("The master password is incorrect or the vault is damaged.") { }
}

public sealed class VaultLockedException : InvalidOperationException
{
    public VaultLockedException() : base("Unlock the vault before performing this operation.") { }
}

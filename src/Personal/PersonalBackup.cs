using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Entryleaf;

internal sealed partial class PersonalVault
{
    // Portable snapshots deliberately have a different signature and key from personal.vault.
    // v1: authenticated header (version, salt, nonce), ciphertext, tag. No tunable input costs.
    static ReadOnlySpan<byte> BackupSignature => "ENTRYBK1"u8;
    static int HeaderSize => BackupSignature.Length + SaltBytes + NonceBytes;
    static readonly UTF8Encoding StrictUtf8 = new(false, true);

    static void CheckBackupPath(string file)
    {
        if (file.Length < 4 || !char.IsAsciiLetter(file[0]) || file[1..3] != ":\\" ||
            file.AsSpan(3).Contains(':') || Path.GetFullPath(file) != file ||
            !file.EndsWith(".elbackup", StringComparison.OrdinalIgnoreCase)) throw Unavailable();
        LocalPath.Check(Path.GetDirectoryName(file)!);
    }

    static void CheckRecoveryKey(byte[] password)
    {
        if (password.Length > 1024 || StrictUtf8.GetCharCount(password) is < 16 or > 256)
            throw Unavailable();
    }

    static AesGcm BackupCipher(byte[] password, ReadOnlySpan<byte> header)
    {
        Span<byte> key = stackalloc byte[32];
        try
        {
            Rfc2898DeriveBytes.Pbkdf2(password, header.Slice(BackupSignature.Length, SaltBytes),
                key, 1_000_000, HashAlgorithmName.SHA256);
            return new AesGcm(key, TagBytes);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    static byte[] EncryptBackup(BrowserCredential[] rows, byte[] password)
    {
        byte[] plain = GC.AllocateArray<byte>(ValidateAndMeasure(rows), pinned: true);
        try
        {
            var image = new byte[HeaderSize + plain.Length + TagBytes];
            Span<byte> header = image.AsSpan(0, HeaderSize);
            BackupSignature.CopyTo(header);
            RandomNumberGenerator.Fill(header[BackupSignature.Length..]);
            using var aes = BackupCipher(password, header);
            WritePlain(plain, rows);
            aes.Encrypt(header[^NonceBytes..], plain, image.AsSpan(HeaderSize, plain.Length),
                image.AsSpan(^TagBytes), header);
            return image;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    static BrowserCredential[] ReadBackup(string file, byte[] password, CredentialBuffers buffers)
    {
        LocalPath.Check(file);
        using var input = File.OpenRead(file);
        long size = input.Length - HeaderSize - TagBytes;
        if (size is < sizeof(int) or > MaxPlainBytes) throw Unavailable();
        byte[] image = new byte[input.Length];
        input.ReadExactly(image);
        ReadOnlySpan<byte> header = image.AsSpan(0, HeaderSize);
        if (!header.StartsWith(BackupSignature)) throw Unavailable();
        using var aes = BackupCipher(password, header);
        byte[] plain = GC.AllocateArray<byte>(checked((int)size), pinned: true);
        try
        {
            aes.Decrypt(header[^NonceBytes..], image.AsSpan(HeaderSize, plain.Length),
                image.AsSpan(^TagBytes), plain, header);
            return ReadPlain(plain, buffers);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal void Backup(string file, byte[] password, byte[] currentMaster)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            try
            {
                CheckBackupPath(file);
                CheckRecoveryKey(password);
                if (Present(file) || CryptographicOperations.FixedTimeEquals(password, currentMaster)) throw Unavailable();
                // Exporting all records under a new key needs fresh authorization, even while unlocked.
                ConfirmMaster(currentMaster);

                using var held = Acquire(directory, create: false);
                if (!Current()) throw new PersonalVaultChangedException();
                using var buffers = new CredentialBuffers();
                var rows = ReadRows(sealedRows, buffers);
                var image = EncryptBackup(rows, password);
                string temp = Path.Combine(Path.GetDirectoryName(file)!, $"{Guid.NewGuid():N}.elbackup.tmp");
                bool staged = false;
                try
                {
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        staged = true;
                        StorageCheckpoint("backup-write");
                        output.Write(image);
                        output.Flush(true);
                    }
                    StorageCheckpoint("backup-flushed");
                    if (!ReadBackup(temp, password, buffers).SequenceEqual(rows)) throw Unavailable();
                    if (!Current()) throw new PersonalVaultChangedException();
                    File.Move(temp, file, overwrite: false);
                    staged = false;
                    StorageCheckpoint("backup-stored");
                }
                finally { if (staged) File.Delete(temp); }
            }
            catch (PersonalVaultChangedException) { throw; }
            catch (IOException ex) { throw new IOException("PERSONAL_VAULT_UNAVAILABLE", ex.HResult); }
            catch (Exception) { throw Unavailable(); }
        }
    }

    internal static PersonalVault Restore(string directory, string file, byte[] password, byte[] newMaster)
    {
        try
        {
            CheckBackupPath(file);
            CheckRecoveryKey(password);
            CheckNewMaster(newMaster);
            if (CryptographicOperations.FixedTimeEquals(password, newMaster) || Exists(directory))
                throw Unavailable();
            // Authenticate and validate all rows before creating anything on the target.
            using var buffers = new CredentialBuffers();
            var rows = ReadBackup(file, password, buffers);
            return OpenCore(directory, newMaster, rows);
        }
        catch (IOException e) when ((e.HResult & 0xffff) is 39 or 112)
        {
            throw new IOException("PERSONAL_VAULT_UNAVAILABLE", e.HResult);
        }
        catch (Exception) { throw Unavailable(); }
    }
}

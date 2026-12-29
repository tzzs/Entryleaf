using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace Entryleaf;

internal sealed class PersonalVaultChangedException() : IOException("PERSONAL_VAULT_CHANGED") { }

internal sealed record VaultListing(int Index, string Origin, string Masked, WindowsBrowserSources.Product Source);

internal sealed partial class PersonalVault : IDisposable
{
    const string FileName = "personal.vault";
    const int MaxPlainBytes = 8 * 1024 * 1024;
    const int MaxFileBytes = MaxPlainBytes + 64 * 1024;
    const int SaltBytes = 32;
    const int NonceBytes = 12;
    const int TagBytes = 16;

    // Format v1 fixes the KDF parameters. Never take a work factor from an untrusted file.
    static ReadOnlySpan<byte> Signature => "ENTRYPV1"u8;
    // Hold the key owner for the entire operation, including calls that consume its spans.
    readonly SessionKeys gate;
    readonly string directory, path;
    readonly byte[] salt;
    byte[] revision = [];
    SealedRecord[] sealedRows = [];
    bool closed;

    sealed class SealedRecord(VaultListing listing, byte[] nonce, byte[] cipher, byte[] tag)
    {
        internal VaultListing Listing { get; } = listing;
        internal int Length => cipher.Length;

        internal VaultFields.Reader Decrypt(AesGcm aes, byte[] buffer)
        {
            var plain = buffer.AsSpan(0, cipher.Length);
            aes.Decrypt(nonce, cipher, tag, plain);
            return new VaultFields.Reader(plain);
        }

        internal void Clear()
        {
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(cipher);
            CryptographicOperations.ZeroMemory(tag);
        }
    }

    PersonalVault(string directory, byte[] salt, byte[] passphrase)
    {
        this.directory = directory;
        path = Path.Combine(directory, FileName);
        this.salt = salt;
        gate = new SessionKeys();
        try
        {
            RandomNumberGenerator.Fill(gate.MemoryKey);
            MasterEntropy(passphrase, salt, gate.Entropy);
        }
        catch { gate.Dispose(); throw; }
    }

    static void MasterEntropy(byte[] passphrase, byte[] salt, Span<byte> destination) =>
        Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, destination, 600_000, HashAlgorithmName.SHA256);

    static void CheckNewMaster(byte[] next)
    {
        if (next.Length > 1024 || StrictUtf8.GetCharCount(next) is < 12 or > 256) throw Unavailable();
    }

    void ConfirmMaster(byte[] current)
    {
        if (current.Length is < 12 or > 1024) throw Unavailable();
        Span<byte> candidate = stackalloc byte[32];
        try
        {
            MasterEntropy(current, salt, candidate);
            if (!CryptographicOperations.FixedTimeEquals(candidate, gate.Entropy)) throw Unavailable();
        }
        finally { CryptographicOperations.ZeroMemory(candidate); }
    }

    static IOException Unavailable() => new("PERSONAL_VAULT_UNAVAILABLE");

    internal static string DefaultDirectory
    {
        get
        {
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                    Environment.SpecialFolderOption.DoNotVerify);
                if (!Path.IsPathFullyQualified(local)) throw Unavailable();
                return Path.Combine(local, "Entryleaf");
            }
            catch (Exception) { throw Unavailable(); }
        }
    }

    // A missing entry is distinct from an inaccessible, offline or redirected one.
    static bool Present(string path, bool directory = false)
    {
        try
        {
            var flags = File.GetAttributes(path);
            if ((flags & (FileAttributes.Offline | FileAttributes.ReparsePoint)) != 0 ||
                flags.HasFlag(FileAttributes.Directory) != directory) throw Unavailable();
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    static bool CheckDirectory(string directory, bool create)
    {
        directory = Path.TrimEndingDirectorySeparator(directory);
        if (directory.Length <= 3 || !char.IsAsciiLetter(directory[0]) || directory[1..3] != ":\\" ||
            directory.AsSpan(3).Contains(':') || Path.GetFullPath(directory) != directory ||
            new DriveInfo(directory[..3]).DriveType != DriveType.Fixed) throw Unavailable();
        string current = directory[..3];
        foreach (string part in directory[3..].Split('\\'))
        {
            if (part.Length == 0 || part[^1] is '.' or ' ') throw Unavailable();
            current = Path.Combine(current, part);
            if (Present(current, directory: true)) continue;
            if (!create) return false;
            if (current == directory)
            {
                StorageCheckpoint("vault-before-directory");
                ProcessHardening.CreateHardenedDirectory(current);
                StorageCheckpoint("vault-directory");
            }
            else Directory.CreateDirectory(current);
            if (!Present(current, directory: true)) throw Unavailable();
        }
        return true;
    }

    internal static bool Exists(string directory)
    {
        try { return CheckDirectory(directory, false) && Present(Path.Combine(directory, FileName)); }
        catch (Exception) { throw Unavailable(); }
    }

    // A separate, empty file stays at the same path across atomic replacements.
    static FileStream Acquire(string directory, bool create)
    {
        // A pre-existing directory can have inherited permissions or have changed since unlock.
        // Never silently rewrite the ACL of a directory we did not just create.
        if (!CheckDirectory(directory, create) || !ProcessHardening.IsDirectoryHardened(directory)) throw Unavailable();
        string path = Path.Combine(directory, "personal.lock");
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Present(path);
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException e) when ((e.HResult & 0xffff) == 32 && attempt < 100)
            {
                Thread.Sleep(10); // Bound the wait for a sharing violation in another session.
            }
        }
    }

    internal static PersonalVault Open(string directory, byte[] passphrase, bool create) =>
        OpenCore(directory, passphrase, create ? [] : null);

    // Restores use the same exclusive create and verified atomic rename as a new vault.
    static PersonalVault OpenCore(string directory, byte[] passphrase, BrowserCredential[]? initial)
    {
        PersonalVault? vault = null;
        try
        {
            if (passphrase is not { Length: >= 12 and <= 1024 }) throw Unavailable();
            if (initial != null) CheckNewMaster(passphrase);
            using var held = Acquire(directory, initial != null);
            string path = Path.Combine(directory, FileName);
            if (initial != null)
            {
                if (Present(path)) throw Unavailable();
                vault = new(directory, RandomNumberGenerator.GetBytes(SaltBytes), passphrase);
                vault.Commit(initial, create: true);
            }
            else
            {
                var image = ReadImage(path);
                vault = new(directory, image.Salt, passphrase);
                using var buffers = new CredentialBuffers();
                vault.sealedRows = vault.PrepareSession(vault.Unseal(image.Cipher, buffers));
                vault.revision = image.Revision;
            }
            return vault;
        }
        catch (Exception error)
        {
            vault?.Dispose();
            if (error is IOException io && (io.HResult & 0xffff) is 39 or 112)
                throw new IOException("PERSONAL_VAULT_UNAVAILABLE", io.HResult);
            throw Unavailable();
        }
    }

    internal int Count
    {
        get
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(closed, this);
                return sealedRows.Length;
            }
        }
    }

    internal VaultListing[] Listings
    {
        get
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(closed, this);
                return sealedRows.Select(row => row.Listing).ToArray();
            }
        }
    }

    internal VaultListing[] Search(string term)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (string.IsNullOrEmpty(term)) return Listings;
            var matches = new List<VaultListing>();
            byte[]? plain = null;
            char[]? text = null;
            using var aes = new AesGcm(gate.MemoryKey, TagBytes);
            try
            {
                foreach (var row in sealedRows)
                {
                    if (!row.Listing.Origin.Contains(term, StringComparison.OrdinalIgnoreCase))
                    {
                        // Reuse bounded scratch space for this search only. No plaintext index.
                        plain ??= GC.AllocateArray<byte>(sealedRows.Max(r => r.Length), pinned: true);
                        text ??= GC.AllocateArray<char>(Math.Min(plain.Length, Csv.MaxField), pinned: true);
                        if (!row.Decrypt(aes, plain).Matches(term, text)) continue;
                    }
                    matches.Add(row.Listing);
                }
            }
            finally
            {
                if (plain != null) CryptographicOperations.ZeroMemory(plain);
                if (text != null) Array.Clear(text);
            }
            return matches.ToArray();
        }
    }

    internal LockedText Reveal(int index)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (index < 0 || index >= sealedRows.Length) throw new ArgumentOutOfRangeException(nameof(index));
            using var aes = new AesGcm(gate.MemoryKey, TagBytes);
            var row = sealedRows[index];
            var plain = GC.AllocateArray<byte>(row.Length, pinned: true);
            try { return row.Decrypt(aes, plain).Reveal(); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
    }

    BrowserCredential[] ReadRows(SealedRecord[] records, CredentialBuffers buffers)
    {
        if (records.Length == 0) return [];
        var result = new BrowserCredential[records.Length];
        using var aes = new AesGcm(gate.MemoryKey, TagBytes);
        var plain = GC.AllocateArray<byte>(records.Max(row => row.Length), pinned: true);
        try
        {
            for (int i = 0; i < records.Length; i++)
            {
                var row = records[i];
                result[i] = row.Decrypt(aes, plain).Read(buffers, row.Listing.Source);
            }
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal void Save(BrowserCredential[] rows)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            try
            {
                if (rows.Length > Csv.MaxRows) throw Unavailable();
                using var held = Acquire(directory, create: false);
                Commit((BrowserCredential[])rows.Clone(), create: false);
            }
            catch (PersonalVaultChangedException) { throw; }
            // Keep the operating system error code for diagnostics, without paths or inner errors.
            catch (IOException ex) { throw new IOException("PERSONAL_VAULT_UNAVAILABLE", ex.HResult); }
            catch (Exception) { throw Unavailable(); }
        }
    }

    // Reuse the normal verified, atomic replacement. No copy of the old key is retained
    // by the replacement, and the initiating session is closed on success.
    internal void ChangeMaster(byte[] current, byte[] next)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            try
            {
                CheckNewMaster(next);
                ConfirmMaster(current);
                if (CryptographicOperations.FixedTimeEquals(current, next)) throw Unavailable();
                using var held = Acquire(directory, create: false);
                if (!Current()) throw new PersonalVaultChangedException();
                using var replacement = new PersonalVault(directory, RandomNumberGenerator.GetBytes(SaltBytes), next);
                replacement.revision = revision;
                using var buffers = new CredentialBuffers();
                replacement.Commit(ReadRows(sealedRows, buffers), create: false, retainSession: false);
                Dispose();
            }
            catch (PersonalVaultChangedException) { throw; }
            catch (IOException ex) { throw new IOException("PERSONAL_VAULT_UNAVAILABLE", ex.HResult); }
            catch (Exception) { throw Unavailable(); }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            closed = true;
            gate.Dispose();
            foreach (var r in sealedRows) r.Clear();
            sealedRows = [];
        }
    }

    SealedRecord[] PrepareSession(BrowserCredential[] items)
    {
        var next = new SealedRecord[items.Length];
        try
        {
            using var aes = new AesGcm(gate.MemoryKey, TagBytes);
            for (int i = 0; i < items.Length; i++)
            {
                next[i] = SealRecord(aes, items[i], i);
                StorageCheckpoint("vault-memory");
            }
            return next;
        }
        catch
        {
            foreach (var row in next) row?.Clear();
            throw;
        }
    }

    static SealedRecord SealRecord(AesGcm aes, BrowserCredential item, int index)
    {
        byte[] plain = GC.AllocateArray<byte>(VaultFields.Size(item), pinned: true);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[TagBytes];
        try
        {
            new VaultFields.Writer(plain).Write(item);
            aes.Encrypt(nonce, plain, cipher, tag);
            return new(new VaultListing(index, item.Origin, item.Masked, item.Source), nonce, cipher, tag);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    static (byte[] Salt, byte[] Cipher, byte[] Revision) ReadImage(string path)
    {
        if (!Present(path)) throw Unavailable();
        using var file = File.OpenRead(path);
        int header = Signature.Length + SaltBytes + sizeof(int);
        if (file.Length <= header || file.Length > MaxFileBytes) throw Unavailable();
        byte[] data = new byte[file.Length];
        file.ReadExactly(data);
        if (!data.AsSpan().StartsWith(Signature) ||
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header - sizeof(int))) != data.Length - header)
            throw Unavailable();
        return (data[Signature.Length..(header - sizeof(int))], data[header..], SHA256.HashData(data));
    }

    bool Current()
    {
        if (!Present(path)) return false;
        using var file = File.OpenRead(path);
        return file.Length <= MaxFileBytes && SHA256.HashData(file).AsSpan().SequenceEqual(revision);
    }

    // Implemented only by the separate storage test project. Calls are erased in the app.
    static partial void StorageCheckpoint(string phase);

    // Complete all fallible validation, including a fresh decrypt, before replacing the old file.
    void Commit(BrowserCredential[] next, bool create, bool retainSession = true)
    {
        byte[] cipher = Seal(next);
        string temp = Path.Combine(directory, $"personal-{Guid.NewGuid():N}.tmp");
        bool staged = false;
        SealedRecord[]? prepared = null;
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                file.Write(Signature);
                file.Write(salt);
                Span<byte> length = stackalloc byte[sizeof(int)];
                BinaryPrimitives.WriteInt32LittleEndian(length, cipher.Length);
                file.Write(length);
                StorageCheckpoint("vault-write");
                file.Write(cipher);
                file.Flush(true);
            }
            StorageCheckpoint("vault-flushed");
            var image = ReadImage(temp);
            using (var buffers = new CredentialBuffers())
                if (!image.Salt.AsSpan().SequenceEqual(salt) || !image.Cipher.AsSpan().SequenceEqual(cipher) ||
                    !Unseal(image.Cipher, buffers).SequenceEqual(next)) throw Unavailable();
            // Build the replacement session before committing the file. A failure here
            // must leave both the old session and the destination unchanged.
            if (retainSession) prepared = PrepareSession(next);
            // Rename within this directory, as for the demo vault. ReplaceFileW can fail
            // while removing the old file (1175). Never delete the active vault ourselves.
            for (int attempt = 0; ; attempt++)
            {
                if (!create && !Current()) throw new PersonalVaultChangedException();
                try
                {
                    File.Move(temp, path, overwrite: !create);
                    break;
                }
                catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33 && attempt < 4)
                {
                    Thread.Sleep(20);
                    // Check both revisions again after a transient sharing violation.
                    if (!ReadImage(temp).Revision.AsSpan().SequenceEqual(image.Revision)) throw Unavailable();
                }
            }
            staged = false;
            StorageCheckpoint("vault-replaced");
            if (prepared != null)
            {
                var previous = sealedRows;
                sealedRows = prepared;
                prepared = null;
                revision = image.Revision;
                foreach (var row in previous) row.Clear();
            }
        }
        finally
        {
            if (prepared != null) foreach (var row in prepared) row.Clear();
            if (staged) File.Delete(temp);
        }
    }

    // One count, then five length-prefixed UTF-8 fields and one source ID per record.
    // Measure first to avoid growing buffers that would leave extra plaintext copies.
    static int ValidateAndMeasure(BrowserCredential[] items)
    {
        if (items.Length > Csv.MaxRows) throw Unavailable();
        var seen = new HashSet<(string Origin, SecretField Username)>(items.Length);
        int size = sizeof(int);
        foreach (var item in items)
        {
            var origin = BrowserCredential.ValidatedOrigin(item);
            if (origin == null || !seen.Add((origin, item.Username))) throw Unavailable();
            size += VaultFields.Size(item) + sizeof(int);
            if (size > MaxPlainBytes) throw Unavailable();
        }
        return size;
    }

    static void WritePlain(Span<byte> plain, BrowserCredential[] items)
    {
        var writer = new VaultFields.Writer(plain);
        writer.Number(items.Length);
        foreach (var item in items)
        {
            writer.Write(item);
            writer.Number((int)item.Source);
        }
    }

    static BrowserCredential[] ReadPlain(ReadOnlySpan<byte> plain, CredentialBuffers buffers)
    {
        if (plain.Length > MaxPlainBytes) throw Unavailable();
        var reader = new VaultFields.Reader(plain);
        int count = reader.Number();
        if (count is < 0 or > Csv.MaxRows) throw Unavailable();
        var items = new BrowserCredential[count];
        for (int i = 0; i < count; i++) items[i] = reader.Read(buffers);
        if (!reader.AtEnd || ValidateAndMeasure(items) != plain.Length) throw Unavailable();
        return items;
    }

    byte[] Seal(BrowserCredential[] items)
    {
        byte[] plain = GC.AllocateArray<byte>(ValidateAndMeasure(items), pinned: true);
        try
        {
            WritePlain(plain, items);
            return ProtectedData.Protect(plain, DataProtectionScope.CurrentUser, optionalEntropy: gate.Entropy);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    BrowserCredential[] Unseal(byte[] cipher, CredentialBuffers buffers)
    {
        // Give DPAPI a pinned managed destination. A compacting collection could
        // otherwise move the returned plaintext before we finish reading it.
        int capacity = Math.Min(cipher.Length, MaxPlainBytes);
        while (true)
        {
            var plain = GC.AllocateArray<byte>(capacity, pinned: true);
            try
            {
                if (ProtectedData.TryUnprotect(cipher, DataProtectionScope.CurrentUser, plain, out int written,
                    optionalEntropy: gate.Entropy))
                    return ReadPlain(plain.AsSpan(0, written), buffers);
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
            // Do not rely on the provider always producing a larger ciphertext.
            if (capacity == MaxPlainBytes) throw Unavailable();
            capacity = MaxPlainBytes;
        }
    }
}

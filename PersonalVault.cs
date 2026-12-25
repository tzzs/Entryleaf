using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Entryleaf;

internal sealed class PersonalVaultChangedException() : IOException("PERSONAL_VAULT_CHANGED") { }

internal sealed record VaultListing(int Index, string Origin, string Masked, WindowsBrowserSources.Product Source);
internal sealed record RevealedSecret(string Username, string Password, string Note);

internal sealed class PersonalVault : IDisposable
{
    const string FileName = "personal.vault";
    const int MaxPlainBytes = 8 * 1024 * 1024;
    const int MaxFileBytes = MaxPlainBytes + 64 * 1024;
    const int SaltBytes = 32;
    const int NonceBytes = 12;
    const int TagBytes = 16;

    // Format v1 fixes the KDF parameters. Never take a work factor from an untrusted file.
    static ReadOnlySpan<byte> Signature => "ENTRYPV1"u8;
    static readonly UTF8Encoding Utf8 = new(false, true);
    readonly object gate = new();
    readonly string directory, path;
    readonly byte[] salt, entropy;
    readonly byte[] memoryKey = RandomNumberGenerator.GetBytes(32);
    byte[] revision = [];
    SealedRecord[] sealedRows = [];
    bool closed;

    sealed class SealedRecord(string origin, string masked, WindowsBrowserSources.Product source,
        byte[] nonce, byte[] cipher, byte[] tag)
    {
        internal string Origin { get; } = origin;
        internal string Masked { get; } = masked;
        internal WindowsBrowserSources.Product Source { get; } = source;
        internal byte[] Nonce { get; } = nonce;
        internal byte[] Cipher { get; } = cipher;
        internal byte[] Tag { get; } = tag;

        internal void Clear()
        {
            CryptographicOperations.ZeroMemory(Nonce);
            CryptographicOperations.ZeroMemory(Cipher);
            CryptographicOperations.ZeroMemory(Tag);
        }
    }

    PersonalVault(string directory, byte[] salt, byte[] passphrase)
    {
        this.directory = directory;
        path = Path.Combine(directory, FileName);
        this.salt = salt;
        entropy = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 600_000, HashAlgorithmName.SHA256, 32);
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
        bool createdLeaf = false;
        foreach (string part in directory[3..].Split('\\'))
        {
            if (part.Length == 0 || part[^1] is '.' or ' ') throw Unavailable();
            current = Path.Combine(current, part);
            if (Present(current, directory: true)) continue;
            if (!create) return false;
            Directory.CreateDirectory(current);
            if (!Present(current, directory: true)) throw Unavailable();
            createdLeaf = current == directory;
        }
        if (createdLeaf) ProcessHardening.HardenDirectory(directory);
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
        if (!CheckDirectory(directory, create)) throw Unavailable();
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

    internal static PersonalVault Open(string directory, byte[] passphrase, bool create)
    {
        PersonalVault? vault = null;
        try
        {
            if (passphrase is not { Length: >= 12 and <= 1024 }) throw Unavailable();
            using var held = Acquire(directory, create);
            string path = Path.Combine(directory, FileName);
            if (create)
            {
                if (Present(path)) throw Unavailable();
                vault = new(directory, RandomNumberGenerator.GetBytes(SaltBytes), passphrase);
                vault.Commit([], create: true);
            }
            else
            {
                var image = ReadImage(path);
                vault = new(directory, image.Salt, passphrase);
                vault.StoreInMemory(vault.Unseal(image.Cipher));
                vault.revision = image.Revision;
            }
            return vault;
        }
        catch (Exception)
        {
            vault?.Dispose();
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
                var list = new VaultListing[sealedRows.Length];
                for (int i = 0; i < sealedRows.Length; i++)
                {
                    var r = sealedRows[i];
                    list[i] = new(i, r.Origin, r.Masked, r.Source);
                }
                return list;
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
            using var aes = new AesGcm(memoryKey, TagBytes);
            for (int i = 0; i < sealedRows.Length; i++)
            {
                var r = sealedRows[i];
                if (r.Origin.Contains(term, StringComparison.OrdinalIgnoreCase) || EntryMatches(aes, r, term))
                    matches.Add(new(i, r.Origin, r.Masked, r.Source));
            }
            return matches.ToArray();
        }
    }

    internal RevealedSecret Reveal(int index)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (index < 0 || index >= sealedRows.Length) throw new ArgumentOutOfRangeException(nameof(index));
            using var aes = new AesGcm(memoryKey, TagBytes);
            var item = UnsealRecord(aes, sealedRows[index]);
            return new(item.Username, item.Password, item.Note);
        }
    }

    // Reconstructs full rows on demand for merge/verification without caching plaintext in the vault.
    internal BrowserCredential[] Rows
    {
        get
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(closed, this);
                var result = new BrowserCredential[sealedRows.Length];
                using var aes = new AesGcm(memoryKey, TagBytes);
                for (int i = 0; i < sealedRows.Length; i++)
                    result[i] = UnsealRecord(aes, sealedRows[i]);
                return result;
            }
        }
    }

    internal void Save(BrowserCredential[] rows)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            try
            {
                if (rows.Length > Import.MaxRows) throw Unavailable();
                using var held = Acquire(directory, create: false);
                Commit((BrowserCredential[])rows.Clone(), create: false);
            }
            catch (PersonalVaultChangedException) { throw; }
            // Keep the operating system error code for diagnostics, without paths or inner errors.
            catch (IOException ex) { throw new IOException("PERSONAL_VAULT_UNAVAILABLE", ex.HResult); }
            catch (Exception) { throw Unavailable(); }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            closed = true;
            CryptographicOperations.ZeroMemory(entropy);
            CryptographicOperations.ZeroMemory(memoryKey);
            foreach (var r in sealedRows) r.Clear();
            sealedRows = [];
        }
    }

    void StoreInMemory(BrowserCredential[] items)
    {
        var next = new SealedRecord[items.Length];
        using var aes = new AesGcm(memoryKey, TagBytes);
        for (int i = 0; i < items.Length; i++) next[i] = SealRecord(aes, items[i]);
        foreach (var old in sealedRows) old.Clear();
        sealedRows = next;
    }

    static SealedRecord SealRecord(AesGcm aes, BrowserCredential item)
    {
        int nLen = Utf8.GetByteCount(item.Name);
        int uLen = Utf8.GetByteCount(item.Url);
        int userLen = Utf8.GetByteCount(item.Username);
        int passLen = Utf8.GetByteCount(item.Password);
        int noteLen = Utf8.GetByteCount(item.Note);
        byte[] plain = new byte[5 * sizeof(int) + nLen + uLen + userLen + passLen + noteLen];
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[TagBytes];
        try
        {
            int pos = 0;
            void WriteField(string s, int len)
            {
                BinaryPrimitives.WriteInt32LittleEndian(plain.AsSpan(pos), len);
                pos += sizeof(int);
                Utf8.GetBytes(s.AsSpan(), plain.AsSpan(pos, len));
                pos += len;
            }
            WriteField(item.Name, nLen);
            WriteField(item.Url, uLen);
            WriteField(item.Username, userLen);
            WriteField(item.Password, passLen);
            WriteField(item.Note, noteLen);
            aes.Encrypt(nonce, plain, cipher, tag);
            return new(item.Origin, item.Masked, item.Source, nonce, cipher, tag);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    static BrowserCredential UnsealRecord(AesGcm aes, SealedRecord record)
    {
        byte[] plain = new byte[record.Cipher.Length];
        try
        {
            aes.Decrypt(record.Nonce, record.Cipher, record.Tag, plain);
            int pos = 0;
            string ReadField()
            {
                int len = BinaryPrimitives.ReadInt32LittleEndian(plain.AsSpan(pos));
                pos += sizeof(int);
                string value = Utf8.GetString(plain, pos, len);
                pos += len;
                return value;
            }
            return new(ReadField(), ReadField(), ReadField(), ReadField(), ReadField(), record.Source);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    static bool EntryMatches(AesGcm aes, SealedRecord record, string term)
    {
        byte[] plain = new byte[record.Cipher.Length];
        try
        {
            aes.Decrypt(record.Nonce, record.Cipher, record.Tag, plain);
            int pos = 0;
            string ReadField()
            {
                int len = BinaryPrimitives.ReadInt32LittleEndian(plain.AsSpan(pos));
                pos += sizeof(int);
                string value = Utf8.GetString(plain, pos, len);
                pos += len;
                return value;
            }
            string name = ReadField();
            _ = ReadField(); // url
            string username = ReadField();
            return name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                username.Contains(term, StringComparison.OrdinalIgnoreCase);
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

    // Complete all fallible validation, including a fresh decrypt, before replacing the old file.
    void Commit(BrowserCredential[] next, bool create)
    {
        byte[] cipher = Seal(next);
        string temp = Path.Combine(directory, $"personal-{Guid.NewGuid():N}.tmp");
        bool staged = false;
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
                file.Write(cipher);
                file.Flush(true);
            }
            var image = ReadImage(temp);
            if (!image.Salt.AsSpan().SequenceEqual(salt) || !image.Cipher.AsSpan().SequenceEqual(cipher) ||
                !Unseal(image.Cipher).SequenceEqual(next)) throw Unavailable();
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
            StoreInMemory(next);
            revision = image.Revision;
        }
        finally { if (staged) File.Delete(temp); }
    }

    // One count, then five length-prefixed UTF-8 fields and one source ID per record.
    // Measure first to avoid growing buffers that would leave extra plaintext copies.
    static int ValidateAndMeasure(BrowserCredential[] items)
    {
        var seen = new HashSet<(string Origin, string Username)>();
        int size = sizeof(int);
        foreach (var item in items)
        {
            if (item == null || !BrowserImport.Validate(item) || !seen.Add((item.Origin, item.Username)))
                throw Unavailable();
            size += 6 * sizeof(int) + Utf8.GetByteCount(item.Name) + Utf8.GetByteCount(item.Url) +
                Utf8.GetByteCount(item.Username) + Utf8.GetByteCount(item.Password) + Utf8.GetByteCount(item.Note);
            if (size > MaxPlainBytes) throw Unavailable();
        }
        return size;
    }

    byte[] Seal(BrowserCredential[] items)
    {
        byte[] plain = new byte[ValidateAndMeasure(items)];
        int position = 0;
        void Number(int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(plain.AsSpan(position), value);
            position += sizeof(int);
        }
        void Text(string value)
        {
            int length = Utf8.GetBytes(value.AsSpan(), plain.AsSpan(position + sizeof(int)));
            Number(length);
            position += length;
        }
        try
        {
            Number(items.Length);
            foreach (var item in items)
            {
                Text(item.Name);
                Text(item.Url);
                Text(item.Username);
                Text(item.Password);
                Text(item.Note);
                Number((int)item.Source);
            }
            return ProtectedData.Protect(plain, entropy, DataProtectionScope.CurrentUser);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    BrowserCredential[] Unseal(byte[] cipher)
    {
        byte[] plain = ProtectedData.Unprotect(cipher, entropy, DataProtectionScope.CurrentUser);
        int position = 0;
        int Number()
        {
            int value = BinaryPrimitives.ReadInt32LittleEndian(plain.AsSpan(position));
            position += sizeof(int);
            return value;
        }
        string Text()
        {
            int length = Number();
            if (length < 0 || length > 3 * Import.MaxField) throw Unavailable();
            string value = Utf8.GetString(plain, position, length);
            position += length;
            return value;
        }
        try
        {
            if (plain.Length > MaxPlainBytes) throw Unavailable();
            int count = Number();
            if (count is < 0 or > Import.MaxRows) throw Unavailable();
            var items = new BrowserCredential[count];
            for (int i = 0; i < count; i++)
                items[i] = new(Text(), Text(), Text(), Text(), Text(), (WindowsBrowserSources.Product)Number());
            if (position != plain.Length || ValidateAndMeasure(items) != plain.Length) throw Unavailable();
            return items;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}

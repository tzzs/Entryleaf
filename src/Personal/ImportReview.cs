using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

internal sealed partial class PersonalVault
{
    // Only listings and encrypted records cross the asynchronous handoff to WPF.
    // The source buffer belongs to this operation, including on cancellation or parse failure.
    internal ImportReview PreviewImport(byte[] bytes, Product source)
    {
        try
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(closed, this);
                using var buffers = new CredentialBuffers();
                return new ImportReview(this, BrowserImport.Preview(bytes, source, ReadRows(sealedRows, buffers), buffers));
            }
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal sealed class ImportReview
    {
        readonly PersonalVault owner;
        readonly byte[] revision;
        readonly SealedRecord[] added, conflicts;
        readonly int[] targets;
        internal int Duplicates { get; }
        internal int Skipped { get; }
        internal int Ambiguous { get; }
        internal VaultListing[] Added => added.Select(r => r.Listing).ToArray();
        internal VaultListing[] Conflicts => conflicts.Select(r => r.Listing).ToArray();

        internal ImportReview(PersonalVault owner, BrowserImport plan)
        {
            this.owner = owner;
            revision = owner.revision;
            targets = plan.ConflictTargets;
            added = owner.PrepareSession(plan.Added);
            conflicts = owner.PrepareSession(plan.Conflicts);
            Duplicates = plan.Duplicates;
            Skipped = plan.Skipped;
            Ambiguous = plan.Ambiguous;
        }

        void EnsureCurrent()
        {
            ObjectDisposedException.ThrowIf(owner.closed, owner);
            if (!ReferenceEquals(revision, owner.revision)) throw new PersonalVaultChangedException();
        }

        internal LockedText ConflictUsername(int index)
        {
            lock (owner.gate)
            {
                EnsureCurrent();
                var row = conflicts[index];
                using var aes = new AesGcm(owner.gate.MemoryKey, TagBytes);
                var plain = GC.AllocateArray<byte>(row.Length, pinned: true);
                try { return row.Decrypt(aes, plain).Username(index); }
                finally { CryptographicOperations.ZeroMemory(plain); }
            }
        }

        internal void Commit(IReadOnlySet<int> replacements)
        {
            lock (owner.gate)
            {
                EnsureCurrent();
                var rows = BrowserImport.Merge(owner.sealedRows, added, conflicts, targets, replacements);
                using var buffers = new CredentialBuffers();
                owner.Save(owner.ReadRows(rows, buffers));
            }
        }
    }
}

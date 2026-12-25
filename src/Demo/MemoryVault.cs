using System;
using System.Collections.Immutable;

namespace Entryleaf;

// Synchronous, UI-thread-only demo boundary. Never use this for real credentials.
internal sealed class MemoryVault
{
    internal ImmutableArray<Account> Entries { get; private set; } = [];
    internal bool Locked { get; private set; } = true;
    internal void Start(params Account[] rows)
    {
        Entries = [..rows];
        Locked = false;
    }
    internal void Append(Account[] additions)
    {
        if (Locked) throw new InvalidOperationException("LOCKED");
        Entries = [..Entries, ..additions];
    }
    internal void Lock()
    {
        Locked = true;
        Entries = [];
    }
}

using System;

namespace Entryleaf;

// Synchronous, UI-thread-only demo boundary. Never use this for real credentials.
internal interface IDemoVault
{
    bool Locked { get; }
    Account[] Snapshot();
    void Start(params Account[] rows);
    void Append(Account[] additions);
    void Lock();
}

internal sealed class MemoryVault : IDemoVault
{
    Account[] entries = [];
    public bool Locked { get; private set; } = true;
    public Account[] Snapshot() => [..entries];
    public void Start(params Account[] rows)
    {
        entries = [..rows];
        Locked = false;
    }
    public void Append(Account[] additions)
    {
        if (Locked) throw new InvalidOperationException("LOCKED");
        entries = [..entries, ..additions];
    }
    public void Lock()
    {
        Locked = true;
        entries = [];
    }
}

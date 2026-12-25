using System;
using System.IO;

namespace Entryleaf;

internal static class LocalPath
{
    internal static void Check(string path)
    {
        var root=Path.GetPathRoot(path);
        if (root==null || root.Length!=3 || new DriveInfo(root).DriveType!=DriveType.Fixed)
            throw new IOException();
        string current=root;
        foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries))
        {
            current=Path.Combine(current,part);
            if ((File.GetAttributes(current)&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)
                throw new IOException();
        }
    }
}

namespace sutty.Core.Sftp;

/// <summary>
/// Local paths for a remote folder. Windows has one name for Dir and dir, or for Makefile and
/// makefile, where the server has two. The first keeps its name. The next gets a numbered one,
/// for a folder together with everything in it, so that neither the content nor the folders of
/// the two mix. Nobody agreed to replace or to fill what already has that numbered name, so it
/// is always a free one, unless this same job made it before.
/// </summary>
internal sealed class LocalDownloadNames
{
    private readonly SftpTransferJobRecord _record;
    private readonly Dictionary<string, string> _folders = new(StringComparer.Ordinal) { };
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);
    // Names that entries of the server have themselves. A numbered name never takes one of them.
    private readonly HashSet<string> _reserved = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILookup<string, string> _children;

    /// <param name="root">The local folder that receives the content of the remote one.</param>
    /// <param name="relativePaths">Every file and folder that is downloaded, relative to the remote folder.</param>
    /// <param name="record">The names this job chose before.</param>
    public LocalDownloadNames(string root, IEnumerable<string> relativePaths, SftpTransferJobRecord record)
    {
        root = Path.GetFullPath(root);
        _record = record;
        _children = relativePaths.ToLookup(Parent, Name, StringComparer.Ordinal);
        _folders[""] = root;
        Reserve("", root);
    }

    /// <summary>The local folder for a remote one, whose parent was asked for before.</summary>
    public string AddFolder(string relativePath)
    {
        var own = Own(relativePath);
        var local = own;
        if (!_used.Add(own))
        {
            // The one this job made before, if it did, so that a restart fills it further.
            local = _record.Chosen(relativePath) is { } chosen &&
                    SshNetSftpService.NumberedPaths(own).Skip(1).Contains(chosen, StringComparer.OrdinalIgnoreCase) && _used.Add(chosen)
                ? chosen : Next(relativePath, own);
        }
        _folders[relativePath] = local;
        Reserve(relativePath, local);
        return local;
    }

    /// <summary>The path a file has by its own name, and whether another entry of this download has it already.</summary>
    public (string Path, bool Taken) AddFile(string relativePath)
    {
        var own = Own(relativePath);
        return (own, !_used.Add(own));
    }

    /// <summary>A numbered name that is free on this PC and that nothing else in this download has.</summary>
    public string Next(string relativePath, string own)
    {
        foreach (var candidate in SshNetSftpService.NumberedPaths(own).Skip(1))
        {
            if (_reserved.Contains(candidate) || File.Exists(candidate) || Directory.Exists(candidate) || !_used.Add(candidate))
                continue;
            _record.Choose(relativePath, candidate);
            return candidate;
        }
        throw new IOException($"Could not find an available local name for: {own}");
    }

    private string Own(string relativePath) =>
        SshNetSftpService.CombineLocalRelative(_folders[Parent(relativePath)], Name(relativePath));

    private void Reserve(string relativeFolder, string local)
    {
        foreach (var name in _children[relativeFolder]) _reserved.Add(Path.Combine(local, name));
    }

    private static string Parent(string relativePath) =>
        relativePath.LastIndexOf('/') is var slash and >= 0 ? relativePath[..slash] : "";

    private static string Name(string relativePath) => relativePath[(relativePath.LastIndexOf('/') + 1)..];
}

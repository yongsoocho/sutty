namespace sutty.Core.Sftp;

public static class LocalLink
{
    /// <summary>
    /// True for symbolic links and junctions. Files and folders kept by OneDrive are reparse points
    /// too, but they are ordinary content and have no link target.
    /// </summary>
    public static bool IsLink(FileSystemInfo item)
    {
        if (!item.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        try { return item.LinkTarget is not null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return true; }
    }
}

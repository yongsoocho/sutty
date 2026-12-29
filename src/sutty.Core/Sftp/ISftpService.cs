using sutty.Core.Models;

namespace sutty.Core.Sftp;

/// <summary>
/// SFTP 파일 시스템 접근 계약.
/// Production remote file operation contract implemented by the SSH.NET adapter.
/// </summary>
public interface ISftpService
{
    Task<IReadOnlyList<RemoteFileEntry>> ListDirectoryAsync(string path, CancellationToken ct = default);

    /// <summary>Reads one regular file through SFTP, rejecting content above the bound without shell commands.</summary>
    Task<byte[]> ReadFileBytesAsync(string remotePath, int maximumBytes, CancellationToken ct = default) =>
        throw new NotSupportedException("This SFTP adapter does not support bounded content verification.");

    /// <summary>Recursively enumerates a remote directory without following symbolic links.</summary>
    Task<IReadOnlyList<RemoteTreeEntry>> EnumerateTreeAsync(
        string path,
        CancellationToken ct = default);

    /// <summary>
    /// Performs a bounded recursive filename search without reading remote file contents
    /// or following symbolic links.
    /// </summary>
    Task<IReadOnlyList<RemoteTreeEntry>> SearchByNameAsync(
        string path,
        string query,
        int maximumResults = 500,
        CancellationToken ct = default);

    /// <summary>
    /// Uploads a file or directory to an exact remote destination. Directory transfers
    /// preserve the complete tree and use resumable per-file checkpoints.
    /// </summary>
    Task<SftpTransferResult> UploadPathAsync(
        string localPath,
        string remotePath,
        SftpTransferOptions? options = null,
        IProgress<SftpTransferProgress>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Downloads a file or directory to an exact local destination. Directory transfers
    /// preserve the complete tree and use resumable per-file checkpoints.
    /// </summary>
    Task<SftpTransferResult> DownloadPathAsync(
        string remotePath,
        string localPath,
        SftpTransferOptions? options = null,
        IProgress<SftpTransferProgress>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// 로컬 파일을 원격 디렉터리에 업로드한다.
    /// progress는 0.0~1.0, ct 취소 시 부분 업로드는 정리하고 OperationCanceledException을 던진다.
    /// </summary>
    Task UploadFileAsync(string localPath, string remoteDirectory, bool overwrite = false,
        IProgress<double>? progress = null, CancellationToken ct = default);

    /// <summary>
    /// 원격 파일을 로컬 경로로 다운로드한다. 부분 다운로드는 임시 파일에 쓰며,
    /// 취소/실패 시 정리한다. overwrite=false이면 기존 로컬 파일을 절대 덮어쓰지 않는다.
    /// </summary>
    Task DownloadFileAsync(string remotePath, string localPath, bool overwrite = false,
        IProgress<double>? progress = null, CancellationToken ct = default);

    /// <summary>파일 또는 디렉터리를 새 원격 경로로 이동/이름 변경한다. 기존 대상은 덮어쓰지 않는다.</summary>
    Task MoveAsync(string sourcePath, string destinationPath, CancellationToken ct = default);

    Task DeleteFileAsync(string path, CancellationToken ct = default);

    /// <summary>비어 있는 원격 디렉터리만 삭제한다.</summary>
    Task DeleteDirectoryAsync(string path, CancellationToken ct = default);

    /// <summary>
    /// Enumerates a bounded, non-destructive preview before recursive deletion.
    /// The service must reject the remote root and must never follow symbolic links.
    /// </summary>
    Task<SftpDeletePreview> PreviewDeleteAsync(string path, CancellationToken ct = default);

    /// <summary>
    /// Removes a file or a complete remote directory tree after the caller has shown
    /// an explicit preview and confirmation. The remote root is always rejected.
    /// </summary>
    Task DeletePathRecursiveAsync(string path, CancellationToken ct = default);

    /// <summary>Reads the current Unix permission mode (0000-7777).</summary>
    Task<int> GetPermissionsAsync(string path, CancellationToken ct = default) =>
        throw new NotSupportedException("This SFTP adapter does not report permissions.");

    /// <summary>
    /// Applies a Unix permission mode (0000-7777). Recursive changes skip symbolic
    /// links so a server cannot make this operation escape the selected tree.
    /// </summary>
    Task ChangePermissionsAsync(
        string path,
        int unixMode,
        bool recursive = false,
        CancellationToken ct = default);

    Task CreateDirectoryAsync(string path, CancellationToken ct = default);
}

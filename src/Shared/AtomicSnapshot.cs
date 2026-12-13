namespace sutty.Storage;

/// <summary>Publish a flushed sibling file. Callers own locking and temporary file cleanup.</summary>
internal static class AtomicSnapshot
{
    internal static void Publish(string staged, string destination)
    {
        if (!File.Exists(destination))
        {
            File.Move(staged, destination);
            return;
        }

        // Readers outside the store lock may briefly prevent replacement on Windows.
        // Retry only sharing/lock violations or ERROR_UNABLE_TO_REMOVE_REPLACED.
        // Never delete the existing snapshot or fall back to writing in place.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Replace(staged, destination, destinationBackupFileName: null);
                return;
            }
            catch (IOException error) when (OperatingSystem.IsWindows() && attempt < 4 &&
                (error.HResult & 0xffff) is 32 or 33 or 1175 &&
                File.Exists(staged) && File.Exists(destination))
            {
                Thread.Sleep(25 << attempt);
            }
        }
    }
}

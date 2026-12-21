using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace Kaos.Settings.Pages.Profiles;

/// <summary>Where deleted profile files go. Tests replace it so nothing reaches the real Recycle Bin.</summary>
public interface IRecycleBin
{
    /// <summary>Moves a file to the Recycle Bin. Throws IOException (or UnauthorizedAccessException) when it can't.</summary>
    void Recycle(string path);
}

/// <summary>The Windows Recycle Bin.</summary>
public sealed class WindowsRecycleBin : IRecycleBin
{
    public void Recycle(string path)
    {
        try
        {
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        }
        catch (OperationCanceledException e)
        {
            throw new IOException("Deleting was cancelled.", e);
        }
    }
}

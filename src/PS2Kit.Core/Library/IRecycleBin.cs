namespace PS2Kit.Core.Library;

/// <summary>Sends a file to the Windows Recycle Bin. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> on failure.</summary>
public interface IRecycleBin
{
    void Send(string path);
}

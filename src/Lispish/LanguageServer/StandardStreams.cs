using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Lispish.LanguageServer;

/// <summary>
/// Moves the process's standard input and output out of reach of the rest of it, including the programs it starts:
/// they find an empty input, and their output goes to standard error.
/// </summary>
internal static class StandardStreams
{
    /// <summary>
    /// The streams that were standard input and output. What cannot be moved is left shared, with a warning.
    /// </summary>
    public static (Stream Input, Stream Output) Take()
    {
        try
        {
            return OperatingSystem.IsWindows() ? TakeHandles() : TakeDescriptors();
        }
        // A server that the rest of the process can write into is better than none.
        catch (Exception e)
        {
            Warn(e.Message);
            return (Console.OpenStandardInput(), Console.OpenStandardOutput());
        }
    }

    private static void Warn(string reason) =>
        Console.Error.WriteLine($"Standard input and output are shared with the programs that are run: {reason}");

    private static (Stream, Stream) TakeDescriptors()
    {
        var streams = (new FileStream(Duplicate(0), FileAccess.Read),
            new FileStream(Duplicate(1), FileAccess.Write, bufferSize: 0));
        using var nothing = File.OpenHandle("/dev/null");
        // From here the copies are what is used, even if a descriptor stays as it was.
        if (Dup2((int)nothing.DangerousGetHandle(), 0) < 0 || Dup2(2, 1) < 0)
            Warn($"error {Marshal.GetLastPInvokeError()}");
        return streams;
    }

    // The runtime's own dup, which marks the copy close-on-exec. fcntl takes variable arguments, which .NET cannot pass
    // on every platform, and macOS has no dup3.
    private static SafeFileHandle Duplicate(int descriptor)
    {
        var copy = SystemNativeDup(descriptor);
        return copy >= 0
            ? new SafeFileHandle(copy, ownsHandle: true)
            : throw new IOException($"Descriptor {descriptor} could not be duplicated");
    }

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_Dup")]
    private static extern nint SystemNativeDup(nint descriptor);

    [DllImport("libc", EntryPoint = "dup2", SetLastError = true)]
    private static extern int Dup2(int from, int to);

    private const int StandardInput = -10, StandardOutput = -11, StandardError = -12;
    private const int InheritFlag = 1;

    private static (Stream, Stream) TakeHandles()
    {
        var input = new SafeFileHandle(GetStdHandle(StandardInput), ownsHandle: false);
        var output = new SafeFileHandle(GetStdHandle(StandardOutput), ownsHandle: false);
        var streams = (new FileStream(input, FileAccess.Read), new FileStream(output, FileAccess.Write, bufferSize: 0));
        // Kept open for the life of the process, and inherited by the programs it starts.
        var nothing = File.OpenHandle("NUL", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Inheritable);
        if (!(SetHandleInformation(input, InheritFlag, 0) && SetHandleInformation(output, InheritFlag, 0)
              && SetStdHandle(StandardInput, nothing.DangerousGetHandle())
              && SetStdHandle(StandardOutput, GetStdHandle(StandardError))))
            Warn($"Windows error {Marshal.GetLastPInvokeError()}");
        nothing.SetHandleAsInvalid();
        return streams;
    }

    [DllImport("kernel32", SetLastError = true)]
    private static extern nint GetStdHandle(int which);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool SetStdHandle(int which, nint handle);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool SetHandleInformation(SafeHandle handle, int mask, int flags);
}

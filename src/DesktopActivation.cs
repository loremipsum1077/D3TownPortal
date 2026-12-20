using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TownPortal;

// One fixed request, scoped to the current user and Windows session.
// A second launch never forwards a command line or opens another workspace.
public static class DesktopActivation
{
    public static string Channel
    {
        get
        {
            using var process = Process.GetCurrentProcess();
            return $"D3TownPortal.Desktop.{process.SessionId}";
        }
    }

    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(uint processId);

    public static bool Notify(string channel)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", channel, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(5000); // Allow the first copy to finish starting Avalonia.
            if (GetNamedPipeServerProcessId(client.SafePipeHandle, out var pid))
                AllowSetForegroundWindow(pid);
            client.WriteByte(1);
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static async Task Listen(string channel, Action activate, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(channel, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    timeout.CancelAfter(TimeSpan.FromSeconds(2));
                    var request = new byte[1];
                    if (await server.ReadAsync(request, timeout.Token).ConfigureAwait(false) == 1 && request[0] == 1)
                        activate();
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(250, stop).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}

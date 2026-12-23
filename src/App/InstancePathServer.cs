using System.IO;
using System.IO.Pipes;
using System.Text;

namespace BBPet;

// Tells a second copy where the running one is.
internal sealed class InstancePathServer : IDisposable
{
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromMilliseconds(900);
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private readonly CancellationTokenSource stopping = new();
    private readonly Task listener;

    public InstancePathServer(string name, string path) =>
        listener = ListenAsync(name, Encoding.UTF8.GetBytes(path + "\n"), stopping.Token);

    public static async Task<string?> TryReadAsync(string name)
    {
        using var deadline = new CancellationTokenSource(LookupTimeout);
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.In, Options);
        try
        {
            await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
            using var reader = new StreamReader(pipe, Encoding.UTF8);
            string? path = await reader.ReadLineAsync(deadline.Token).ConfigureAwait(false);
            return !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) ? path : null;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // Versions without a path endpoint can still receive the activation event.
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ConfigurationStore.Log("读取当前 BBPet 实例路径失败", error);
            return null;
        }
    }

    private static async Task ListenAsync(string name, byte[] response, CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, Options);
                // A client can leave while connecting or reading. That must not stop the service for later launches.
                try
                {
                    await pipe.WaitForConnectionAsync(cancellation).ConfigureAwait(false);
                    await pipe.WriteAsync(response, cancellation).ConfigureAwait(false);
                }
                catch (IOException error) { ConfigurationStore.Log("返回当前 BBPet 实例路径失败", error); }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { ConfigurationStore.Log("启动 BBPet 实例路径服务失败", error); }
    }

    public void Dispose()
    {
        stopping.Cancel();
        listener.GetAwaiter().GetResult();
        stopping.Dispose();
    }
}

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ManagedMpd.Tests;

/// <summary>
/// A scripted MPD server listening on an ephemeral loopback port that accepts sequential connections,
/// sends the MPD greeting, and replies to each received line using a caller-provided callback.
/// </summary>
internal sealed class FakeMpdServer : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly Task loop;
    private readonly Func<string, byte[]?> script;

    public FakeMpdServer(Func<string, byte[]?> script, string greeting = "OK MPD 0.23.0\n", bool acceptMultipleClients = false)
    {
        this.script = script;
        listener.Start();
        loop = ServeAsync(greeting, acceptMultipleClients);
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public List<string> Received { get; } = [];

    public int AcceptedConnections => Volatile.Read(ref acceptedConnections);

    private int acceptedConnections;

    public static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    public static byte[] Binary(string header, byte[] data, string tail = "OK\n") =>
        [.. Text(header + $"binary: {data.Length}\n"), .. data, .. Text("\n" + tail)];

    private async Task ServeAsync(string greeting, bool acceptMultipleClients)
    {
        do
        {
            try
            {
                using TcpClient client = await listener.AcceptTcpClientAsync(stop.Token);
                Interlocked.Increment(ref acceptedConnections);
                NetworkStream stream = client.GetStream();
                await stream.WriteAsync(Text(greeting), stop.Token);
                using StreamReader reader = new(stream, new UTF8Encoding(false));
                while (await reader.ReadLineAsync(stop.Token) is { } line)
                {
                    lock (Received) Received.Add(line);
                    byte[]? reply = script(line);
                    if (reply is null) break;
                    if (reply.Length > 0) await stream.WriteAsync(reply, stop.Token);
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException or SocketException)
            {
                if (stop.IsCancellationRequested) break;
            }
        }
        while (acceptMultipleClients && !stop.IsCancellationRequested);
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        listener.Stop();
        await loop;
        stop.Dispose();
    }
}

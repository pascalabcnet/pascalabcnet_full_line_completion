using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace FullLineCompletion.Tests.TestSupport;

internal sealed record StubRequest(string Method, string Path, string Body);

/// <summary>
/// Минимальный HTTP-сервер на TcpListener, изображающий llama-server
/// (детерминированный, без внешних процессов и сети за пределами loopback).
/// </summary>
internal sealed class StubLlamaServer : IDisposable
{
    private readonly TcpListener listener;
    private readonly CancellationTokenSource cts = new();
    private readonly Task acceptLoop;
    private int disposed;

    public StubLlamaServer(Func<StubRequest, (int Status, string Body)>? handler = null)
    {
        Handler = handler ?? (_ => (404, "{}"));
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        BaseUrl = $"http://127.0.0.1:{port}";
        acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public string BaseUrl { get; }

    public ConcurrentQueue<StubRequest> Requests { get; } = new();

    public Func<StubRequest, (int Status, string Body)> Handler { get; set; }

    private async Task AcceptLoopAsync()
    {
        while (!cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cts.Token);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                using var buffer = new MemoryStream();
                var chunk = new byte[8192];
                var headerEnd = -1;
                while (headerEnd < 0)
                {
                    int read = await stream.ReadAsync(chunk, 0, chunk.Length);
                    if (read <= 0)
                        return;
                    buffer.Write(chunk, 0, read);
                    headerEnd = FindHeaderEnd(buffer.GetBuffer(), (int)buffer.Length);
                }

                var raw = buffer.GetBuffer();
                int length = (int)buffer.Length;
                var headerText = Encoding.ASCII.GetString(raw, 0, headerEnd);
                var lines = headerText.Split("\r\n");
                var requestLine = lines[0].Split(' ');
                var method = requestLine[0];
                var path = requestLine.Length > 1 ? requestLine[1] : "/";

                var contentLength = 0;
                const string contentLengthPrefix = "Content-Length:";
                foreach (var line in lines)
                {
                    if (line.StartsWith(contentLengthPrefix, StringComparison.OrdinalIgnoreCase))
                        contentLength = int.Parse(line[contentLengthPrefix.Length..].Trim(), CultureInfo.InvariantCulture);
                }

                int bodyStart = headerEnd + 4;
                while (length - bodyStart < contentLength)
                {
                    int read = await stream.ReadAsync(chunk, 0, chunk.Length);
                    if (read <= 0)
                        break;
                    buffer.Write(chunk, 0, read);
                    raw = buffer.GetBuffer();
                    length = (int)buffer.Length;
                }

                int bodyLength = Math.Max(0, Math.Min(contentLength, length - bodyStart));
                var body = Encoding.UTF8.GetString(raw, bodyStart, bodyLength);
                var request = new StubRequest(method, path, body);
                Requests.Enqueue(request);

                var (status, responseBody) = Handler(request);
                var payload = Encoding.UTF8.GetBytes(responseBody);
                var head = $"HTTP/1.1 {status} {StatusText(status)}\r\n" +
                           "Content-Type: application/json\r\n" +
                           $"Content-Length: {payload.Length}\r\n" +
                           "Connection: close\r\n\r\n";
                var headBytes = Encoding.ASCII.GetBytes(head);
                await stream.WriteAsync(headBytes, 0, headBytes.Length);
                await stream.WriteAsync(payload, 0, payload.Length);
                await stream.FlushAsync();
            }
            catch
            {
                // Клиент оборвал соединение — для заглушки это штатный сценарий.
            }
        }
    }

    private static int FindHeaderEnd(byte[] data, int length)
    {
        for (int index = 0; index + 3 < length; index++)
        {
            if (data[index] == '\r' && data[index + 1] == '\n' && data[index + 2] == '\r' && data[index + 3] == '\n')
                return index;
        }

        return -1;
    }

    private static string StatusText(int status) => status switch
    {
        200 => "OK",
        400 => "Bad Request",
        404 => "Not Found",
        500 => "Internal Server Error",
        503 => "Service Unavailable",
        _ => "Status"
    };

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;

        cts.Cancel();
        listener.Stop();
        try
        {
            acceptLoop.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Цикл уже завершился.
        }

        cts.Dispose();
    }
}

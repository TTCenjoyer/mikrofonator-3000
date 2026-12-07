using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace FiltrMikrofonu;

// One bounded request per connection. Only the current Windows user can connect.
internal sealed class RemoteControlServer : IDisposable
{
    public const string PipeName = "Mikrofonator3000.Control.v1";
    private readonly CancellationTokenSource stop = new();
    private readonly Func<JsonObject, Task<JsonObject>> handle;
    public Task Completion { get; }
    public RemoteControlServer(Func<JsonObject, Task<JsonObject>> handle, string pipeName = PipeName)
    { this.handle = handle; Completion = Task.Run(() => ListenAsync(pipeName)); }

    private async Task ListenAsync(string name)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                JsonObject reply;
                try
                {
                    using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, true);
                    var line = new StringBuilder();
                    var ch = new char[1];
                    while (await reader.ReadAsync(ch.AsMemory(), timeout.Token) > 0 && ch[0] != '\n')
                    { if (line.Length >= 16384) throw new InvalidDataException("Za duże polecenie."); line.Append(ch[0]); }
                    var request = JsonNode.Parse(line.ToString()) as JsonObject ?? throw new InvalidDataException("Nieprawidłowe polecenie.");
                    reply = await handle(request).WaitAsync(timeout.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { reply = new JsonObject { ["ok"] = false, ["error"] = ex.Message }; }
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
                await writer.WriteLineAsync(reply.ToJsonString().AsMemory(), timeout.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException) { }
            // Avoid a tight retry if another instance owns the pipe.
            if (!stop.IsCancellationRequested) try { await Task.Delay(20, stop.Token); } catch (OperationCanceledException) { }
        }
    }
    public void Dispose() => stop.Cancel();
}

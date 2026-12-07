using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace MikrofonatorStreamDeck;

internal static class Program
{
    public static async Task Main(string[] args)
    {
        string Arg(string key) { int i = Array.IndexOf(args, key); return i >= 0 && i + 1 < args.Length ? args[i + 1] : ""; }
        if (!int.TryParse(Arg("-port"), out int port) || port is < 1 or > 65535) return;
        try
        {
            using var socket = new ClientWebSocket();
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), CancellationToken.None);
            using var host = new PluginHost(socket, new BridgeClient().Request);
            await host.Send(new JsonObject { ["event"] = Arg("-registerEvent"), ["uuid"] = Arg("-pluginUUID") });
            await host.Run();
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
    }
}

internal sealed class BridgeClient(string pipeName = "Mikrofonator3000.Control.v1")
{
    public async Task<JsonObject> Request(JsonObject request)
    {
        using var timeout = new CancellationTokenSource(1600);
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(timeout.Token);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, true);
        await writer.WriteLineAsync(request.ToJsonString().AsMemory(), timeout.Token);
        string line = await reader.ReadLineAsync(timeout.Token) ?? throw new IOException("Brak odpowiedzi aplikacji.");
        return JsonNode.Parse(line) as JsonObject ?? throw new IOException("Nieprawidłowa odpowiedź.");
    }
}

internal sealed class PluginHost(WebSocket socket, Func<JsonObject, Task<JsonObject>> request) : IDisposable
{
    private sealed record Key(string Action, JsonObject Settings);
    private readonly ConcurrentDictionary<string, Key> keys = new();
    private readonly ConcurrentDictionary<string, string> rendered = new();
    private readonly SemaphoreSlim sending = new(1), bridge = new(1);
    private readonly CancellationTokenSource stop = new();
    private JsonObject? state;
    public async Task Send(JsonObject message)
    {
        await sending.WaitAsync(stop.Token);
        try { await socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, stop.Token); }
        finally { sending.Release(); }
    }
    private async Task<JsonObject> Call(JsonObject command)
    {
        await bridge.WaitAsync(stop.Token);
        try { return await request(command); } finally { bridge.Release(); }
    }
    public async Task Run()
    {
        var polling = Poll();
        try
        {
            var buffer = new byte[8192];
            while (!stop.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, stop.Token);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    message.Write(buffer, 0, result.Count);
                    if (message.Length > 262144) throw new InvalidDataException("Za duży komunikat Stream Deck.");
                } while (!result.EndOfMessage);
                if (JsonNode.Parse(message.ToArray()) is JsonObject e) await Handle(e);
            }
        }
        finally { stop.Cancel(); try { await polling; } catch (OperationCanceledException) { } }
    }
    public async Task Handle(JsonObject e)
    {
        string evt = Text(e, "event"), context = Text(e, "context");
        string action = Text(e, "action").Split('.').Last();
        var payload = e["payload"] as JsonObject ?? new();
        if (evt == "willDisappear") { keys.TryRemove(context, out _); rendered.TryRemove(context, out _); return; }
        if (evt is "willAppear" or "didReceiveSettings")
        {
            keys[context] = new(action, (payload["settings"] as JsonObject)?.DeepClone().AsObject() ?? new());
            rendered.TryRemove(context, out _); await Render(context); return;
        }
        if (evt == "sendToPlugin")
        {
            JsonObject catalog;
            try { catalog = await Call(new() { ["command"] = "catalog" }); }
            catch { catalog = new() { ["ok"] = false, ["error"] = "Uruchom Mikrofonator 3000 w wersji 1.19 lub nowszej." }; }
            await Send(new() { ["event"] = "sendToPropertyInspector", ["context"] = context,
                ["action"] = Text(e, "action"), ["payload"] = catalog }); return;
        }
        // Only a physical keyDown executes commands. Appearance, polling and settings never do.
        if (evt != "keyDown" || !keys.TryGetValue(context, out var key)) return;
        try
        {
            var settings = payload["settings"] as JsonObject ?? key.Settings;
            var reply = await Call(BuildCommand(key.Action, settings));
            if (reply["ok"]?.GetValue<bool>() != true) throw new IOException(Text(reply, "error"));
            state = reply;
            await Send(new() { ["event"] = "showOk", ["context"] = context });
            foreach (string ctx in keys.Keys) await Render(ctx);
        }
        catch (Exception ex)
        {
            await Send(new() { ["event"] = "showAlert", ["context"] = context });
            await Send(new() { ["event"] = "logMessage", ["payload"] = new JsonObject { ["message"] = "Mikrofonator: " + ex.Message } });
        }
    }
    public static JsonObject BuildCommand(string action, JsonObject s) => action switch
    {
        "microphone" => new() { ["command"] = "microphone", ["mode"] = Text(s, "mode", "toggle") },
        "preset" => new() { ["command"] = "preset", ["id"] = Text(s, "preset", "NormalUsage") },
        "effect" => new() { ["command"] = "effect", ["id"] = Text(s, "effect", "Reverb"), ["mode"] = Text(s, "mode", "toggle") },
        "monitor" => new() { ["command"] = "monitor", ["mode"] = Text(s, "mode", "toggle") },
        "gain" => new() { ["command"] = "gain", ["id"] = Text(s, "channel", "output"), ["delta"] = s["delta"]?.DeepClone() ?? JsonValue.Create(1) },
        "filterpreset" => new() { ["command"] = "filterPreset", ["id"] = Text(s, "effect", "Eq"),
            ["preset"] = Text(s, "filterPreset"), ["enable"] = s["enable"]?.DeepClone() ?? JsonValue.Create(true) },
        "show" => new() { ["command"] = "show" },
        _ => throw new ArgumentException("Nieznana akcja.")
    };
    private async Task Poll()
    {
        while (!stop.IsCancellationRequested)
        {
            if (!keys.IsEmpty)
            {
                try { state = await Call(new() { ["command"] = "state" }); }
                catch { state = null; }
                foreach (string context in keys.Keys) await Render(context);
            }
            await Task.Delay(750, stop.Token);
        }
    }
    private async Task Render(string context)
    {
        if (!keys.TryGetValue(context, out var key)) return;
        var s = key.Settings; var current = state;
        bool online = current?["ok"]?.GetValue<bool>() == true;
        bool active = false;
        string title = key.Action switch
        {
            "microphone" => "MIKROFON", "preset" => Text(s, "label", PresetName(Text(s, "preset", "NormalUsage"))),
            "effect" => Text(s, "effect", "Reverb"), "monitor" => "ODSŁUCH",
            "gain" => (Text(s, "channel", "output") == "input" ? "WEJŚCIE" : "WYJŚCIE") + "\n" + Text(s, "delta", "1") + " dB",
            "filterpreset" => Text(s, "effect", "Eq") + "\n" + Text(s, "filterPreset", "Wybierz").Replace("saved:", "").Replace("factory:", ""),
            _ => "APLIKACJA"
        };
        if (!online) title += "\nBRAK APKI";
        else switch (key.Action)
        {
            case "microphone": active = current!["requested"]?.GetValue<bool>() == true;
                title += current["recovering"]?.GetValue<bool>() == true ? "\nŁĄCZENIE" : current["busy"]?.GetValue<bool>() == true ? "\nCZEKAJ" : active ? "\nWŁĄCZONY" : "\nWYŁĄCZONY"; break;
            case "preset": active = Text(current!, "preset") == Text(s, "preset", "NormalUsage"); break;
            case "effect": active = current!["effects"]?[Text(s, "effect", "Reverb")]?.GetValue<bool>() == true; title += active ? "\nWŁ." : "\nWYŁ."; break;
            case "monitor": active = current!["monitor"]?.GetValue<bool>() == true; title += active ? "\nWŁ." : "\nWYŁ."; break;
            case "gain": title += "\n" + Text(current!, Text(s, "channel", "output") + "Db") + " dB"; break;
        }
        string signature = title + active + online;
        if (rendered.TryGetValue(context, out string? previous) && previous == signature) return;
        rendered[context] = signature;
        await Send(new() { ["event"] = "setState", ["context"] = context, ["payload"] = new JsonObject { ["state"] = active ? 1 : 0 } });
        await Send(new() { ["event"] = "setTitle", ["context"] = context, ["payload"] = new JsonObject { ["title"] = title, ["target"] = 0 } });
    }
    internal static string Text(JsonObject o, string key, string fallback = "") => o[key]?.ToString() ?? fallback;
    private static string PresetName(string id) => id switch { "Reference" => "Alastor", "Clean" => "Czysty", "Radio" => "Telefon", "Megaphone" => "Megafon", "Anonymous" => "Anonim", "NormalUsage" => "Normal usage", _ => id };
    public void Dispose() => stop.Cancel();
}

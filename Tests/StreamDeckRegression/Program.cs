using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using FiltrMikrofonu;
using MikrofonatorStreamDeck;

internal static class Regression
{
    private static void Check(bool success, string message) { if (!success) throw new Exception(message); }
    public static async Task Main()
    {
        string pipe = "Mikrofonator.Tests." + Guid.NewGuid().ToString("N");
        var commands = new ConcurrentQueue<string>();
        using var control = new RemoteControlServer(r =>
        {
            string command = r["command"]?.ToString() ?? "state";
            commands.Enqueue(command);
            if (command == "fail") throw new ArgumentException("test error");
            return Task.FromResult(new JsonObject { ["ok"] = true, ["echo"] = r.DeepClone() });
        }, pipe);
        var client = new BridgeClient(pipe);
        var response = await client.Request(new() { ["command"] = "preset", ["id"] = "NormalUsage", ["unicode"] = "Głos żółć" });
        Check(response["echo"]?["unicode"]?.ToString() == "Głos żółć", "UTF-8 pipe roundtrip");
        Check((await client.Request(new() { ["command"] = "fail" }))["ok"]?.GetValue<bool>() == false, "Error must return structured failure");
        Check((await client.Request(new() { ["command"] = "state" }))["ok"]?.GetValue<bool>() == true, "Server must survive handler error");
        using (var malformed = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await malformed.ConnectAsync(1000);
            using var writer = new StreamWriter(malformed, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(malformed, leaveOpen: true);
            await writer.WriteLineAsync("not json");
            Check(JsonNode.Parse((await reader.ReadLineAsync())!)?["ok"]?.GetValue<bool>() == false, "Malformed command rejection");
        }
        Check((await client.Request(new() { ["command"] = "state" }))["ok"]?.GetValue<bool>() == true, "Server must survive malformed client");
        control.Dispose(); await control.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        bool timedOut = false;
        try { await client.Request(new() { ["command"] = "state" }); } catch (OperationCanceledException) { timedOut = true; }
        Check(timedOut, "Offline connection must time out");
        using (var restarted = new RemoteControlServer(r => Task.FromResult(new JsonObject { ["ok"] = true }), pipe))
            Check((await client.Request(new()))["ok"]?.GetValue<bool>() == true, "Reconnect after app restart");

        Check(PluginHost.BuildCommand("microphone", new())["mode"]?.ToString() == "toggle", "Default mic action");
        Check(PluginHost.BuildCommand("microphone", new() { ["mode"] = "off" })["mode"]?.ToString() == "off", "Explicit Stop");
        Check(PluginHost.BuildCommand("filterpreset", new() { ["effect"] = "Eq", ["filterPreset"] = "saved:Mój EQ", ["enable"] = false })["enable"]?.GetValue<bool>() == false, "Per-filter preset preserves enable option");
        Check(PluginHost.BuildCommand("gain", new() { ["delta"] = -2.5 })["delta"]?.GetValue<double>() == -2.5, "Negative gain");

        using var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        using var tcpClient = new TcpClient();
        var accept = listener.AcceptTcpClientAsync();
        await tcpClient.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using var tcpServer = await accept;
        using var pluginSocket = WebSocket.CreateFromStream(tcpClient.GetStream(), false, null, TimeSpan.FromSeconds(30));
        using var elgato = WebSocket.CreateFromStream(tcpServer.GetStream(), true, null, TimeSpan.FromSeconds(30));
        bool online = true, running = false;
        commands.Clear();
        using var host = new PluginHost(pluginSocket, r =>
        {
            string c = r["command"]!.ToString(); commands.Enqueue(c);
            if (!online) throw new IOException("offline");
            if (c == "microphone") running = r["mode"]?.ToString() switch { "on" => true, "off" => false, _ => !running };
            return Task.FromResult(new JsonObject { ["ok"] = true, ["running"] = running, ["requested"] = running, ["preset"] = "Studio", ["effects"] = new JsonObject { ["Reverb"] = true } });
        });
        var run = host.Run();
        async Task Emit(string evt, string mode = "toggle") => await elgato.SendAsync(Encoding.UTF8.GetBytes(new JsonObject
        { ["event"] = evt, ["context"] = "key1", ["action"] = "pl.ttc.mikrofonator3000.microphone", ["payload"] = new JsonObject { ["settings"] = new JsonObject { ["mode"] = mode } } }.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);
        async Task UntilTitle(string fragment)
        {
            using var timeout = new CancellationTokenSource(6000);
            var buffer = new byte[16384];
            while (true)
            {
                var part = await elgato.ReceiveAsync(buffer, timeout.Token);
                var data = JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, part.Count));
                if (data?["event"]?.ToString() == "setTitle" && data["payload"]?["title"]?.ToString().Contains(fragment) == true) return;
            }
        }
        await Emit("willAppear"); await UntilTitle("WYŁĄCZONY");
        await Emit("didReceiveSettings"); await Emit("keyUp"); await Task.Delay(150);
        Check(!commands.Contains("microphone"), "Loading profile/settings/keyUp must NEVER change microphone");
        await Emit("keyDown", "on"); await UntilTitle("WŁĄCZONY");
        Check(commands.Count(c => c == "microphone") == 1, "Exactly one command per physical press");
        running = false; await UntilTitle("WYŁĄCZONY");
        online = false; await UntilTitle("BRAK APKI");
        online = true; await UntilTitle("WYŁĄCZONY");
        Check(commands.Count(c => c == "microphone") == 1, "Reconnect/polling must not toggle microphone");
        await Emit("keyDown", "off"); await Task.Delay(150);
        Check(!running, "Explicit off is idempotent");
        host.Dispose(); try { await run; } catch (OperationCanceledException) { }
        Console.WriteLine("PASS: pipe UTF-8, structured errors, malformed input, offline timeout, restart; command mapping; real WebSocket appearance/settings/keyUp safety, keyDown, live status and reconnect. No audio devices opened.");
    }
}

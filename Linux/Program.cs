using System.Diagnostics;
using System.Runtime.InteropServices;
using FiltrMikrofonu.Audio;

const int SampleRate = 48000;
const int FramesPerBlock = 960;
const string VirtualSink = "mikrofonator3000";

if (args.Contains("--help"))
{
    Console.WriteLine("Mikrofonator Linux: [--source NAZWA] [--preset czysty|studio|telefon|megafon|alastor|anonim]\n" +
        "--list-devices pokazuje źródła PipeWire/PulseAudio; --self-test testuje DSP bez używania mikrofonu.\n" +
        "Podczas działania wpisz nazwę presetu lub 'quit'. W komunikatorze wybierz 'Monitor of Mikrofonator_3000'.");
    return 0;
}
if (args.Contains("--list-devices"))
{
    Console.WriteLine("Źródła:");
    Console.WriteLine(Run("pactl", "list", "short", "sources"));
    Console.WriteLine("Wyjścia:");
    Console.WriteLine(Run("pactl", "list", "short", "sinks"));
    return 0;
}

VoiceFilter preset = ParsePreset(ValueAfter("--preset") ?? "czysty");
var settings = new FilterSettings(preset, 1, 1, 1, Noise: new NoiseSettings(NeuralEnabled: false));
if (args.Contains("--self-test"))
{
    using var testProcessor = new AudioProcessor(SampleRate, settings);
    var samples = new float[FramesPerBlock];
    for (int block = 0; block < 20; block++)
    {
        for (int i = 0; i < samples.Length; i++)
            samples[i] = .1f * MathF.Sin(2 * MathF.PI * 440 * (block * samples.Length + i) / SampleRate);
        testProcessor.Process(samples, settings, out _, out _);
        if (samples.Any(sample => !float.IsFinite(sample)))
            throw new Exception("DSP zwrócił niepoprawną próbkę.");
    }
    Console.WriteLine("PASS: DSP na Linux");
    return 0;
}

if (!OperatingSystem.IsLinux())
    throw new PlatformNotSupportedException("Ta wersja używa PipeWire/PulseAudio na Linux.");
string source = ValueAfter("--source") ?? Run("pactl", "get-default-source").Trim();
if (string.IsNullOrWhiteSpace(source))
    throw new Exception("Nie znaleziono domyślnego mikrofonu. Użyj --list-devices i --source NAZWA.");

int? moduleId = null;
Process? recorder = null;
Process? player = null;
var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
try
{
    if (!Run("pactl", "list", "short", "sinks").Split('\n').Any(line => line.Split('\t').Skip(1).FirstOrDefault() == VirtualSink))
    {
        string result = Run("pactl", "load-module", "module-null-sink",
            $"sink_name={VirtualSink}", "sink_properties=device.description=Mikrofonator_3000").Trim();
        moduleId = int.Parse(result);
    }

    recorder = StartPipe("parec", true, "--raw", "--format=float32le", $"--rate={SampleRate}",
        "--channels=1", "--latency-msec=20", $"--device={source}");
    player = StartPipe("pacat", false, "--raw", "--format=float32le", $"--rate={SampleRate}",
        "--channels=1", "--latency-msec=20", $"--device={VirtualSink}");
    using var processor = new AudioProcessor(SampleRate, settings);
    Console.WriteLine($"Mikrofon: {source}");
    Console.WriteLine($"W komunikatorze wybierz: Monitor of Mikrofonator_3000 ({VirtualSink}.monitor)");
    Console.WriteLine("Presety: czysty, studio, telefon, megafon, alastor, anonim. Wpisz nazwę albo quit. Ctrl+C kończy.");

    if (ValueAfter("--seconds") is string duration)
        _ = Task.Delay(TimeSpan.FromSeconds(int.Parse(duration))).ContinueWith(_ => stop.Cancel());

    if (!Console.IsInputRedirected) _ = Task.Run(() =>
    {
        while (!stop.IsCancellationRequested)
        {
            string? line = Console.ReadLine()?.Trim();
            if (line is null || line.Equals("quit", StringComparison.OrdinalIgnoreCase))
            {
                stop.Cancel();
                return;
            }
            try
            {
                var next = ParsePreset(line);
                Volatile.Write(ref settings, settings with { Filter = next });
                Console.WriteLine($"Preset: {line}");
            }
            catch (ArgumentException ex) { Console.Error.WriteLine(ex.Message); }
        }
    });

    var audio = Task.Run(() =>
    {
        byte[] bytes = new byte[FramesPerBlock * sizeof(float)];
        while (!stop.IsCancellationRequested)
        {
            recorder.StandardOutput.BaseStream.ReadExactly(bytes);
            var samples = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
            processor.Process(samples, Volatile.Read(ref settings), out _, out _);
            player.StandardInput.BaseStream.Write(bytes);
        }
    });
    var cancelled = Task.Delay(Timeout.Infinite, stop.Token);
    var finished = await Task.WhenAny(audio, cancelled);
    if (finished == audio) await audio;
    return 0;
}
finally
{
    stop.Cancel();
    StopPipe(recorder);
    StopPipe(player);
    if (moduleId is int id)
        try { Run("pactl", "unload-module", id.ToString()); }
        catch (Exception ex) { Console.Error.WriteLine($"Nie można usunąć wirtualnego mikrofonu: {ex.Message}"); }
}

string? ValueAfter(string option)
{
    int index = Array.IndexOf(args, option);
    if (index < 0) return null;
    if (index + 1 >= args.Length) throw new ArgumentException($"Brak wartości po {option}.");
    return args[index + 1];
}

static VoiceFilter ParsePreset(string text) => text.Trim().ToLowerInvariant() switch
{
    "czysty" or "clean" => VoiceFilter.Clean,
    "studio" => VoiceFilter.Studio,
    "telefon" => VoiceFilter.Radio,
    "megafon" => VoiceFilter.Megaphone,
    "alastor" => VoiceFilter.Reference,
    "anonim" => VoiceFilter.Anonymous,
    _ => throw new ArgumentException($"Nieznany preset: {text}")
};

static string Run(string file, params string[] arguments)
{
    using var process = new Process { StartInfo = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true } };
    foreach (string argument in arguments) process.StartInfo.ArgumentList.Add(argument);
    process.Start();
    string output = process.StandardOutput.ReadToEnd();
    string error = process.StandardError.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0) throw new Exception($"{file}: {error.Trim()}");
    return output;
}

static Process StartPipe(string file, bool capture, params string[] arguments)
{
    var process = new Process { StartInfo = new ProcessStartInfo(file)
    {
        RedirectStandardOutput = capture,
        RedirectStandardInput = !capture,
        RedirectStandardError = false
    } };
    foreach (string argument in arguments) process.StartInfo.ArgumentList.Add(argument);
    process.Start();
    if (process.WaitForExit(250))
        throw new Exception($"{file} zakończył się przed uruchomieniem audio (kod {process.ExitCode}).");
    return process;
}

static void StopPipe(Process? process)
{
    if (process is null) return;
    try { if (!process.HasExited) { process.Kill(); process.WaitForExit(2000); } }
    catch (InvalidOperationException) { }
    finally { process.Dispose(); }
}

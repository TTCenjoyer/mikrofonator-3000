using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using FiltrMikrofonu.Audio;

namespace FiltrMikrofonu;

public partial class MainWindow
{
    private RemoteControlServer? remoteControl;
    private Dictionary<string, CheckBox> RemoteEffects => new()
    {
        ["Eq"] = EqToggle, ["HighPass"] = HighPassToggle, ["LowPass"] = LowPassToggle,
        ["Distortion"] = DistortionToggle, ["Normalizer"] = NormalizerToggle,
        ["Compression"] = CompressionToggle, ["Pitch"] = PitchToggle,
        ["Preverb"] = BeforeToggle, ["Reverb"] = RoomToggle, ["Echo"] = EchoToggle,
        ["Gate"] = GateToggle, ["Denoise"] = DenoiseToggle, ["Aec"] = AecToggle
    };
    private void StartRemoteControl() => remoteControl = new(request =>
        Dispatcher.InvokeAsync(() => HandleRemote(request)).Task);

    private JsonObject RemoteState() => new()
    {
        ["ok"] = true, ["version"] = "1.19", ["running"] = session is not null,
        ["requested"] = microphoneRequested, ["busy"] = busy, ["recovering"] = recovering,
        ["preset"] = FilterBox.SelectedValue is VoiceFilter p ? p.ToString() : "",
        ["monitor"] = MonitorToggle.IsChecked == true,
        ["inputDb"] = InputSlider.Value, ["outputDb"] = OutputSlider.Value,
        ["effects"] = new JsonObject(RemoteEffects.Select(p =>
            new KeyValuePair<string, JsonNode?>(p.Key, JsonValue.Create(p.Value.IsChecked == true))))
    };
    private static bool RemoteEnabled(string mode, bool current) => mode switch
    { "on" => true, "off" => false, "toggle" => !current, _ => throw new ArgumentException("Nieprawidłowy tryb.") };

    private JsonObject HandleRemote(JsonObject request)
    {
        if (closing) throw new InvalidOperationException("Aplikacja jest zamykana.");
        string command = request["command"]?.GetValue<string>() ?? "state";
        string id = request["id"]?.GetValue<string>() ?? "";
        string mode = request["mode"]?.GetValue<string>() ?? "toggle";
        switch (command)
        {
            case "state": break;
            case "catalog":
                var catalog = RemoteState();
                catalog["presets"] = new JsonArray(Filters.Select(p => (JsonNode)new JsonObject
                    { ["id"] = p.Id.ToString(), ["name"] = p.Title }).ToArray());
                var libraries = new JsonObject();
                foreach (string key in RemoteEffects.Keys.Where(k => k != "Aec"))
                {
                    var choices = VoicePresets.Names.Where(p => VoicePresets.Uses(key, VoicePresets.Settings(p.Id)))
                        .Select(p => (JsonNode)new JsonObject { ["id"] = "factory:" + p.Id, ["name"] = p.Name + " (fabryczny)" })
                        .Concat(filterPresetStore.Names(key).Select(n => (JsonNode)new JsonObject { ["id"] = "saved:" + n, ["name"] = n }));
                    libraries[key] = new JsonArray(choices.ToArray());
                }
                catalog["filterPresets"] = libraries;
                return catalog;
            case "microphone":
                bool enabled = RemoteEnabled(mode, microphoneRequested);
                if (enabled == microphoneRequested) break;
                if (busy && !recovering) throw new InvalidOperationException("Trwa zmiana urządzenia. Spróbuj za chwilę.");
                if (enabled && (Microphone is null || Output is null || IsCableLoop))
                    throw new InvalidOperationException("Wybierz prawidłowy mikrofon i wyjście w aplikacji.");
                // Start/recovery is asynchronous, so Stop remains available during recovery.
                _ = ToggleMicrophoneAsync(); break;
            case "preset":
                var card = Filters.FirstOrDefault(p => p.Id.ToString() == id)
                    ?? throw new ArgumentException("Nieznany preset.");
                if (card.Id == VoiceFilter.NormalUsage && normalUsage is null)
                    throw new InvalidOperationException("Najpierw zapisz Normal usage w aplikacji.");
                applyingPreset = true;
                try { FilterBox.SelectedValue = card.Id; } finally { applyingPreset = false; }
                ApplyPreset(card.Id); break;
            case "effect":
                if (!RemoteEffects.TryGetValue(id, out var toggle)) throw new ArgumentException("Nieznany filtr.");
                toggle.IsChecked = RemoteEnabled(mode, toggle.IsChecked == true); break;
            case "filterPreset":
                if (!RemoteEffects.TryGetValue(id, out var effect) || id == "Aec") throw new ArgumentException("Nieznany filtr.");
                string name = request["preset"]?.GetValue<string>() ?? "";
                FilterPreset? selected = null;
                if (name.StartsWith("saved:", StringComparison.Ordinal)) selected = filterPresetStore.Get(id, name[6..]);
                else if (name.StartsWith("factory:", StringComparison.Ordinal) && Enum.TryParse<VoiceFilter>(name[8..], out var factory)
                    && VoicePresets.Names.Any(p => p.Id == factory) && VoicePresets.Uses(id, VoicePresets.Settings(factory)))
                    selected = new(Manual: VoicePresets.Settings(factory));
                if (selected is null) throw new ArgumentException("Preset nie jest dostępny.");
                ApplyFilterPreset(id, selected);
                if (request["enable"]?.GetValue<bool>() != false) effect.IsChecked = true;
                break;
            case "monitor":
                if (busy) throw new InvalidOperationException("Trwa zmiana audio. Spróbuj za chwilę.");
                MonitorToggle.IsChecked = RemoteEnabled(mode, MonitorToggle.IsChecked == true); break;
            case "gain":
                Slider slider = id switch { "input" => InputSlider, "output" => OutputSlider,
                    _ => throw new ArgumentException("Nieznany kanał.") };
                double delta = request["delta"]?.GetValue<double>() ?? 0;
                if (!double.IsFinite(delta) || Math.Abs(delta) > 24) throw new ArgumentException("Nieprawidłowa zmiana dB.");
                slider.Value = Math.Clamp(slider.Value + delta, slider.Minimum, slider.Maximum); break;
            case "show":
                Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); break;
            default: throw new ArgumentException("Nieznane polecenie.");
        }
        return RemoteState();
    }
}

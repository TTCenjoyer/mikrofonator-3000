using System.Text.Json.Nodes;
using FiltrMikrofonu.Audio;

internal static class LatencyProbe
{
    internal static void Run()
    {
        const int rate=48000;
        int Impulse(Func<float,float> process)
        {
            int peak=-1; float maximum=0;
            for(int i=0;i<rate*2;i++)
            {
                float output=process(i==0?.1f:0);
                if(Math.Abs(output)>maximum){maximum=Math.Abs(output);peak=i;}
            }
            if(maximum<1e-5)throw new Exception("Impulse not detected");
            return peak;
        }
        void Report(string name,int frames)=>Console.WriteLine($"{name}: {frames} samples = {frames*1000.0/rate:F3} ms at {rate} Hz");
        using(var neural=new NeuralNoiseReducer(rate))Report("RNNoise dry alignment",Impulse(s=>neural.Process(s,new(),rate)));
        using(var noise=new NoiseProcessor(rate,new()))Report("Noise stage including RNNoise alignment",Impulse(noise.Process));
        var eq=new ManualFilters(rate,new());Report("EQ bypass delay",Impulse(eq.Process));
        foreach(bool preverb in new[]{false,true})
        {
            var settings=new FilterSettings(VoiceFilter.Clean,1,1,1,BeforeMilliseconds:1100,
                BeforeEnabled:preverb,BeforeMix:0,Noise:new(),Manual:new());
            using var audio=new AudioProcessor(rate,settings);
            using var aec=new EchoCancellationProcessor(rate);
            var frame=new float[480]; int peak=-1,offset=0;float maximum=0;
            for(int n=0;n<200;n++)
            {
                Array.Clear(frame); if(n==0)frame[0]=.1f;
                aec.Process(frame,1000000000+(long)(offset*10000000.0/rate),new(),null);
                audio.Process(frame,settings,out _,out _);
                for(int j=0;j<frame.Length;j++)if(Math.Abs(frame[j])>maximum){maximum=Math.Abs(frame[j]);peak=offset+j;}
                offset+=frame.Length;
            }
            int expected=2464+(preverb?52800:0);
            if(peak!=expected)throw new Exception($"Unexpected latency: {peak}, expected {expected}");
            Report(preverb?"Full DSP with 1100 ms preverb (direct voice)":"Full DSP without preverb, AEC disabled",peak);
        }
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FiltrMikrofonu");
        foreach(string name in new[]{"settings.json","normal-usage.json"})
        {
            string path=Path.Combine(folder,name);if(!File.Exists(path))continue;
            var root=JsonNode.Parse(File.ReadAllText(path))!;var saved=root["Settings"]??root;
            Console.WriteLine($"Last saved {name}: preverb={saved["BeforeEnabled"]?.ToString()??"false"}; preverb time={saved["BeforeMilliseconds"]}; AEC={saved["Noise"]?["EchoCancellationEnabled"]}; neural={saved["Noise"]?["NeuralEnabled"]}; denoise={saved["Noise"]?["DenoiseEnabled"]}");
        }
        Console.WriteLine("Render queue target: 28 ms; capture requested buffer: 24 ms; playback requested latency: 32 ms. These are configuration values, not measured hardware delays, and must not be blindly added as fixed latency.");
    }
}

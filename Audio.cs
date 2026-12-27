using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.IO;

static class Log {
    public static readonly string Folder=Path.GetFullPath("Logs");
    static readonly string file=Path.Combine(Folder,$"{DateTime.Now:yyyyMMdd_HHmmss}_{Environment.ProcessId}.log");
    public static bool Failed;
    public static void Write(string text){
        try{
            lock(Folder){
                Directory.CreateDirectory(Folder);
                File.AppendAllText(file,$"{DateTime.Now:HH:mm:ss.fff} {text}\n");
            }
        } catch { Failed=true; }
    }
}

sealed record Device(string Id,string Name,bool Muted) {
    public override string ToString()=>Name+(Muted?"  [静音]":"");
    public static Device[] List(DataFlow flow){
        using var en=new MMDeviceEnumerator();
        string def=null;
        try{using var d=en.GetDefaultAudioEndpoint(flow,Role.Multimedia);def=d.ID;}catch(Exception e){Log.Write(e.Message);}
        var result=new List<Device>();
        foreach(var d in en.EnumerateAudioEndPoints(flow,DeviceState.Active)){
            using(d){
                var item=new Device(d.ID,d.FriendlyName,d.AudioEndpointVolume.Mute);
                if(item.Id==def)result.Insert(0,item);else result.Add(item);
                Log.Write($"{flow} {item}");
            }
        }
        return result.ToArray();
    }
}

sealed class Session:IDisposable {
    readonly MMDeviceEnumerator devices=new();
    MMDevice source,sink;
    WasapiCapture capture;
    WasapiOut output;
    readonly VoiceGate audio=new();
    Engine engine; Chime tone;
    readonly object gate=new();
    bool closed;
    public bool Relay {get=>audio.Enabled;set=>audio.Enabled=value;}
    public event Action<float,string,bool> Frame;
    public event Action<string> Error;
    public void Start(Device from,bool loop,Device to){
        Log.Write($"source={from} loopback={loop} reminder={to}");
        source=devices.GetDevice(from.Id);
        capture=loop?new WasapiLoopbackCapture(source):new WasapiCapture(source);
        Log.Write($"mix={capture.WaveFormat}");
        var format=new WaveFormat(16000,16,1);
        capture.WaveFormat=format;
        if(to!=null){
            sink=devices.GetDevice(to.Id);
            output=new WasapiOut(sink,AudioClientShareMode.Shared,true,120);

            output.PlaybackStopped+=(_,a)=>Fail("播放设备停止",a.Exception);
            tone=new Chime(audio.Buffer);output.Init(tone);
            output.Play();
        }
        try{engine=new Engine();}catch(Exception ex){throw new Exception("识别模型加载失败",ex);}
        capture.DataAvailable+=(_,e)=>{
            lock(gate){
                if(closed||e.BytesRecorded==0)return;
                try{
                    audio.Accept(e.Buffer,e.BytesRecorded);
                    var samples=new float[e.BytesRecorded/2];float peak=0;
                    for(int i=0;i<samples.Length;i++)
                        peak=Math.Max(peak,Math.Abs(samples[i]=BitConverter.ToInt16(e.Buffer,i*2)/32768f));
                    var (text,end)=engine.Feed(samples);
                    Frame?.Invoke(peak,text,end);
                }catch(Exception ex){Fail("识别处理失败",ex);}
            }
        };
        capture.RecordingStopped+=(_,a)=>Fail("采集设备停止",a.Exception);
        capture.StartRecording();
    }
    void Fail(string context,Exception ex){
        if(closed)return;
        Log.Write($"{context} {ex}");
        Error?.Invoke(context+" "+ex?.Message);
    }
    public void Alert(int level,double volume)=>tone?.Play(level,volume);
    public void CancelAlert()=>tone?.Cancel();
    public void Silence()=>Relay=false;
    public void Dispose(){
        lock(gate){closed=true;}
        foreach(var part in new IDisposable[]{capture,output,engine,source,sink,devices})
            try{part?.Dispose();}catch(Exception e){Log.Write(e.ToString());}
    }
}

sealed class VoiceGate {
    public readonly BufferedWaveProvider Buffer=new(new WaveFormat(16000,16,1)){
        BufferDuration=TimeSpan.FromMilliseconds(600),DiscardOnBufferOverflow=true
    };
    readonly object sync=new();
    bool enabled;
    public bool Enabled{
        get{lock(sync)return enabled;}
        set{lock(sync){
            enabled=value;
            if(!enabled)Buffer.ClearBuffer();
        }}
    }
    public void Accept(byte[] data,int count){
        lock(sync){if(enabled)Buffer.AddSamples(data,0,count);}
    }
}

sealed class CableMeter:IDisposable {
    readonly MMDeviceEnumerator en=new();
    MMDevice render,input;
    public float Peak {get;private set;}
    public string Warning {get;private set;}="";
    public static Device Pair(Device from,IEnumerable<Device> choices){
        if(from==null)return null;
        var list=choices.Where(x=>x.Name.Contains("Cable",StringComparison.OrdinalIgnoreCase)).ToArray();
        static string Label(string s)=>s[(s.LastIndexOf('(')+1)..].TrimEnd(')');
        return list.FirstOrDefault(x=>Label(x.Name).Equals(Label(from.Name),StringComparison.OrdinalIgnoreCase))
            ??(list.Length==1?list[0]:null);
    }
    public CableMeter(Device from,Device to){
        try{render=en.GetDevice(to.Id);input=en.GetDevice(from.Id);Log.Write($"CABLE_PAIR out={to} in={from}");}
        catch{Dispose();throw;}
    }
    public void Sample(){
        Peak=Math.Max(Peak,render.AudioMeterInformation.MasterPeakValue);
        static bool Off(MMDevice d)=>d.AudioEndpointVolume.Mute||d.AudioEndpointVolume.MasterVolumeLevelScalar<=0;
        Warning=Off(render)?"虚拟扬声器静音或音量为零":Off(input)?"虚拟麦克风静音或音量为零":"";
    }
    public void Report(float received){
        Log.Write($"CABLE_WINDOW render_peak={Peak:F5} input_peak={received:F5} warning={Warning}");
        Peak=0;
    }
    public void Dispose(){render?.Dispose();input?.Dispose();en.Dispose();}

    public static async Task<bool> Probe(Device from,Device to){
        using var en=new MMDeviceEnumerator();
        using var dev=en.GetDevice(from.Id);
        using var mic=new WasapiCapture(dev){WaveFormat=new WaveFormat(16000,16,1)};
        double best=0;
        mic.DataAvailable+=(_,e)=>{
            int n=e.BytesRecorded/2;
            if(n<160)return;
            double x=0,y=0;
            for(int i=0;i<n;i++){
                double a=2*Math.PI*830*i/16000;
                double v=BitConverter.ToInt16(e.Buffer,2*i)/32768.0;
                x+=v*Math.Cos(a);y+=v*Math.Sin(a);
            }
            double strength=2*Math.Sqrt(x*x+y*y)/n;
            if(strength>best)Volatile.Write(ref best,strength);
        };
        mic.StartRecording();
        await Task.Delay(350);
        double baseline=Volatile.Read(ref best);
        await Chime.Preview(to,1,.45);
        await Task.Delay(200);
        double result=Volatile.Read(ref best);
        bool ok=result>Math.Max(.002,baseline*3);
        Log.Write($"CABLE_PROBE out={to} in={from} baseline={baseline:F5} tone={result:F5} ok={ok}");
        return ok;
    }
}

using NAudio.Wave;
using NAudio.CoreAudioApi;
using System.IO;

sealed class Detector(string[] keys,long cooldown){
    readonly Dictionary<string,int> seen=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,long> last=new(StringComparer.OrdinalIgnoreCase);
    string tail="",prefix="",lastText="";
    long boundary;
    bool first=true;
    readonly int keep=Math.Max(0,keys.Select(k=>k.Length).DefaultIfEmpty(1).Max()-1);
    public List<(string key,bool alert)> Update(string text,bool end,long now){
        if(first&&text.Length>0){
            prefix=now-boundary<=1500?tail:"";
            first=false;
        }
        if(text.Length>0)lastText=text;
        string joined=prefix+text;
        var hits=new List<(string,bool)>();
        foreach(var key in keys){
            int n=0;
            for(int i=Math.Max(0,prefix.Length-key.Length+1);(i=joined.IndexOf(key,i,StringComparison.OrdinalIgnoreCase))>=0;i+=key.Length)n++;
            int old=seen.GetValueOrDefault(key);
            for(int j=old;j<n;j++){
                bool alert=!last.TryGetValue(key,out var t)||now-t>=cooldown;
                if(alert)last[key]=now;
                hits.Add((key,alert));
            }
            seen[key]=Math.Max(old,n);
        }
        if(end){
            string completed=prefix+lastText;
            tail=lastText.Length==0?"":completed[Math.Max(0,completed.Length-keep)..];
            boundary=now;first=true;prefix=lastText="";seen.Clear();
        }
        return hits;
    }
    public static int Test(bool withAudio){
        var d=new Detector(["张伟","李明"],5000);
        void Check(string s,bool end,long t,string expected){
            string actual=string.Join(",",d.Update(s,end,t).Select(h=>h.key+(h.alert?"+":"-")));
            if(actual!=expected)throw new Exception(actual+" expected "+expected);
        }
        Check("张伟",false,0,"张伟+");
        Check("张伟和李明",false,100,"李明+");
        Check("张",false,200,"");
        Check("张伟和李明张伟",true,1900,"张伟-");
        Check("张伟李明",true,5000,"张伟+,李明-");
        Check("张伟张伟李明",true,11000,"张伟+,张伟-,李明+");
        Check("请张",true,18000,"");
        Check("伟和李明",false,18600,"张伟+,李明+");
        Check("伟和李明说",true,18900,"");
        Check("张",true,25000,"");
        Check("伟",true,28000,"");
        var tone=new Chime(new BufferedWaveProvider(new WaveFormat(16000,16,1)));
        for(int i=0;i<3;i++){
            int size=new[]{16000,48000,96000}[i];
            var b=new byte[size+16000];
            tone.Play(i,.55);tone.Read(b,0,b.Length);
            if(!b.Skip(size-16000).Take(16000).Any(v=>v!=0)||b.Skip(size).Any(v=>v!=0))throw new Exception("tone duration");
            tone.Play(i,.55);tone.Cancel();tone.Read(b,0,b.Length);
            if(b.Any(v=>v!=0))throw new Exception("tone cancel");
        }
        var voice=new VoiceGate();
        var output=new Chime(voice.Buffer);
        byte[] sample=[10,0,20,0],received=new byte[4];
        voice.Accept(sample,4);output.Read(received,0,4);
        if(received.Any(v=>v!=0))throw new Exception("idle leak");
        voice.Enabled=true;
        voice.Accept(sample,4);output.Read(received,0,4);
        if(!received.SequenceEqual(sample))throw new Exception("relay");
        voice.Accept(sample,4);voice.Enabled=false;voice.Accept(sample,4);
        output.Read(received,0,4);
        if(received.Any(v=>v!=0))throw new Exception("mute leak");
        for(int round=0;withAudio && round<2;round++){
            using var engine=new Engine();
            using var wav=new AudioFileReader("demo.wav");
            float[] data=new float[1280];bool found=false;
            while(wav.Read(data,0,data.Length)>0)found|=engine.Feed(data).Item1.Contains("张伟");
            if(!found)throw new Exception("model reuse");
        }
        File.WriteAllText("regression.txt",$"11 detector checks, 3 relay checks, 3 chime durations and cancellations passed; audio checks={withAudio}");
        return 0;
    }
}

sealed class Chime(BufferedWaveProvider voice):IWaveProvider {
    public WaveFormat WaveFormat=>voice.WaveFormat;
    int pos,total;double gain;
    public void Play(int level,double volume){lock(this){pos=0;total=new[]{8000,24000,48000}[level];gain=volume*15000;}}
    public void Cancel(){lock(this)total=0;}
    public int Read(byte[] b,int offset,int count){
        int read=voice.Read(b,offset,count);
        lock(this){
            for(int i=offset;i<offset+read&&pos<total;i+=2,pos++){
                int phase=pos%8000;
                double env=Math.Min(1,phase/320.0)*Math.Clamp((6600-phase)/1800.0,0,1);
                var value=BitConverter.ToInt16(b,i)+gain*env*Math.Sin(phase*2*Math.PI*830/16000);
                BitConverter.TryWriteBytes(b.AsSpan(i,2),(short)Math.Clamp(value,-32768,32767));
            }
        }
        return read;
    }
    public static async Task Preview(Device target,int level,double volume){
        using var en=new MMDeviceEnumerator();
        using var dev=en.GetDevice(target.Id);
        using var player=new WasapiOut(dev,AudioClientShareMode.Shared,true,120);
        var tone=new Chime(new BufferedWaveProvider(new WaveFormat(16000,16,1)));
        player.Init(tone);tone.Play(level,volume);player.Play();
        await Task.Delay(new[]{800,1800,3300}[level]);
    }
}

using NAudio.Wave;
using NAudio.CoreAudioApi;
using System.IO;

static class Verify {
    // Align repeated utterances at different offsets from the forced split.
    public static int Benchmark(){
        using var wav=new AudioFileReader("demo.wav");
        if(wav.WaveFormat.SampleRate!=16000||wav.WaveFormat.Channels!=1)return 2;
        var clip=new float[(int)wav.Length/4];
        if(wav.Read(clip,0,clip.Length)!=clip.Length)return 2;
        int start=Array.FindIndex(clip,x=>Math.Abs(x)>.004);
        int stop=Array.FindLastIndex(clip,x=>Math.Abs(x)>.004);
        if(start<0)return 2;
        clip=clip[Math.Max(0,start-320)..Math.Min(stop+640,clip.Length)];
        using var report=new StreamWriter("benchmark.txt");
        foreach(int offset in new[]{0,400,800,1200}){
        foreach(int limit in new[]{20,60}){
            using var engine=new Engine(limit);
            var detector=new Detector(["张伟","李明"],0);
            if(offset>0)engine.Feed(new float[offset*16]);
            int hits=0,other=0,cuts=0;
            const int repetitions=24;
            for(int i=0;i<repetitions;i++){
                for(int k=0;k<clip.Length;k+=1280){
                    var (t,end)=engine.Feed(clip[k..Math.Min(k+1280,clip.Length)]);
                    if(end)cuts++;
                    foreach(var h in detector.Update(t,end,(long)(i*clip.Length+k)/16)){
                        if(h.key=="张伟")hits++;else other++;
                    }
                }
            }
            var final=engine.Feed(new float[16000]);
            foreach(var h in detector.Update(final.Item1,true,(long)repetitions*clip.Length/16)){
                if(h.key=="张伟")hits++;else other++;
            }
            report.WriteLine($"offset={offset}ms limit={limit}s clip={clip.Length/16}ms expected={repetitions} detections={hits} control={other} endpoints={cuts}");
            report.Flush();
        }
        }
        return 0;
    }
    public static int Run(){
        try{
            const string cable="VB-Audio Cable A";
            var dst=Device.List(DataFlow.Render).Single(d=>d.Name.Contains(cable));
            var src=Device.List(DataFlow.Capture).Single(d=>d.Name.Contains(cable));
            using var en=new MMDeviceEnumerator();
            using var device=en.GetDevice(dst.Id);
            using var player=new WasapiOut(device,AudioClientShareMode.Shared,true,120);
            using var demo=new WaveFileReader("demo.wav");
            player.Init(demo);
            using var loop=new Session();
            using var input=new Session();
            int[] packets=new int[2];float[] peaks=new float[2];bool[] hit=new bool[2];
            void Watch(Session s,int i){
                s.Error+=msg=>Log.Write(msg);
                s.Frame+=(v,t,end)=>{packets[i]++;peaks[i]=Math.Max(peaks[i],v);hit[i]|=t.Contains("张伟");};
            }
            Watch(loop,0);Watch(input,1);
            loop.Start(dst,true,null);input.Start(src,false,null);
            Thread.Sleep(400);
            player.Play();Thread.Sleep((int)demo.TotalTime.TotalMilliseconds+1300);
            for(int i=0;i<2;i++)Log.Write($"verify {(i==0?"loop":"cable")} packets={packets[i]} peak={peaks[i]} hit={hit[i]}");
            return hit.All(v=>v)?0:1;
        }catch(Exception ex){Log.Write(ex.ToString());return 2;}
    }
}

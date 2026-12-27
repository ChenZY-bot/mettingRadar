using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NAudio.Wave;
using SherpaOnnx;

class Engine : IDisposable {
    static OnlineRecognizer cached; readonly OnlineRecognizer rec;
    readonly OnlineStream stream;
    readonly bool reusable;
    public Engine(int limit=60){
        reusable=limit==60;
        var cfg=new OnlineRecognizerConfig();
        cfg.ModelConfig.Zipformer2Ctc.Model="model/model.int8.onnx";
        cfg.ModelConfig.Tokens="model/tokens.txt";
        cfg.ModelConfig.NumThreads=2;
        cfg.EnableEndpoint=1; cfg.Rule3MinUtteranceLength=limit;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        rec=(reusable?Interlocked.Exchange(ref cached,null):null)??new OnlineRecognizer(cfg);
        stream=rec.CreateStream();
        Log.Write($"engine ready ms={watch.ElapsedMilliseconds}");
    }
    public (string,bool) Feed(float[] data){
        stream.AcceptWaveform(16000,data);
        while(rec.IsReady(stream)) rec.Decode(stream);
        var line=rec.GetResult(stream).Text.Replace(" ","");
        var end=rec.IsEndpoint(stream);
        if(end) rec.Reset(stream);
        return (line,end);
    }
    public void Dispose(){stream.Dispose();if(!reusable||Interlocked.CompareExchange(ref cached,rec,null)!=null)rec.Dispose();}
}
partial class Radar:Window {
    readonly ComboBox mode=new(){ItemsSource=new[]{"系统输出 · WASAPI 回环","虚拟声卡 · 静默会议","麦克风 · 语音测试"},SelectedIndex=0};
    readonly ComboBox source=new(),sink=new();
    readonly TextBox words=new(){ToolTip="多个姓名用逗号分隔"};
    readonly CheckBox relay=new(){Content="命中后恢复会议原声",IsChecked=true},detail=new(){Content="详细日志（含识别文本及姓名）"};
    readonly TextBlock hint=new(){TextWrapping=TextWrapping.Wrap},state=new(){TextWrapping=TextWrapping.Wrap},health=new(){TextWrapping=TextWrapping.Wrap},line=new(){TextWrapping=TextWrapping.Wrap};
    readonly Button start=new(){Content="开始监听"},test=new(){Content="自检 8 秒"},refresh=new(){Content="刷新设备"},mute=new(){Content="重新静默",IsEnabled=false},logs=new(){Content="打开日志"};
    readonly ProgressBar meter=new(){Height=9,Maximum=1};
    readonly System.Windows.Threading.DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(200)};
    readonly Button mixer=new(){Content="打开应用音量混合器",Padding=new Thickness(8)};
    readonly Button probe=new(){Content="测试虚拟通道",Padding=new Thickness(8)};
    readonly TextBlock routeInfo=new(){TextWrapping=TextWrapping.Wrap,Foreground=Brushes.DarkSlateBlue};
    readonly StackPanel route=new();
    Device[] renders=[];
    Device paired;
    CableMeter cable;
    void RouteHint(){
        paired=CableMeter.Pair(source.SelectedItem as Device,renders);
        probe.IsEnabled=paired!=null&&current==null;
        routeInfo.Text=paired==null?"未找到对应虚拟扬声器，请刷新设备":
            $"① 在会议或播放器内把输出改为「{paired}」。也可在混合器中只修改该应用。\n② 系统默认输出和提醒仍选真实耳机。保持播放且不要静音。\n③ 通道测试会向虚拟线发送短音，请先断开其他使用该虚拟麦克风的应用。";
    }
    Session current;
    readonly Button missed=new(){Content="标记漏报",IsEnabled=false};
    long maxGap,lastHit;
    float intervalPeak;
    int intervalPackets,markers;
    long began,lastPacket,lastSignal,lastReport;
    int packets;
    float peak,windowPeak;
    bool checking,recognized;
    static long Now=>Environment.TickCount64;
    static bool Cable(Device d)=>d.Name.Contains("Cable",StringComparison.OrdinalIgnoreCase);
    public Radar(){
        Title="会议雷达   /   0.1.5";Width=545;Height=815;FontSize=15;
        Background=Brushes.AliceBlue;
        var p=new StackPanel{Margin=new Thickness(22)};
        Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var links=new WrapPanel();
        links.Children.Add(mixer);links.Children.Add(probe);
        route.Children.Add(routeInfo);route.Children.Add(links);
        source.SelectionChanged+=(_,_)=>RouteHint();
        mixer.Click+=(_,_)=>{
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:apps-volume"){UseShellExecute=true});}
            catch(Exception ex){Log.Write(ex.ToString());state.Text="请打开 Windows 设置 → 系统 → 声音 → 音量混合器";}
        };
        probe.Click+=async(_,_)=>{
            if(current!=null||paired==null||source.SelectedItem is not Device from)return;
            if(MessageBox.Show(this,"请先暂停播放，并确认没有通话使用该虚拟麦克风。向 "+paired+" 发送测试音？","测试虚拟通道",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            mode.IsEnabled=source.IsEnabled=refresh.IsEnabled=probe.IsEnabled=start.IsEnabled=test.IsEnabled=false;
            state.Text="正在测试虚拟声卡…";
            try{
                state.Text=await CableMeter.Probe(from,paired)?"通道通过。请将会议或播放器输出指定到上方虚拟扬声器，再播放并自检。":"未检测到测试音，请检查两端音量和配对后重试。";
            }catch(Exception ex){Log.Write(ex.ToString());state.Text="通道测试失败 "+ex.Message;}
            finally{mode.IsEnabled=source.IsEnabled=refresh.IsEnabled=probe.IsEnabled=start.IsEnabled=test.IsEnabled=true;}
        };
        var actions=new WrapPanel();
        foreach(var b in new[]{start,test,mute,missed,refresh,logs}){
            b.Padding=new Thickness(9,8,9,8);b.Margin=new Thickness(0,0,6,4);actions.Children.Add(b);
        }
        foreach(var x in new FrameworkElement[]{
            new TextBlock{Text="会议雷达",FontSize=26,FontWeight=FontWeights.Bold},
            mode,hint,new TextBlock{Text="监听来源"},source,route,
            new TextBlock{Text="提示音与恢复播放设备"},sink,
            new TextBlock{Text="姓名或别称 · 逗号分隔"},words,Options(),relay,detail,actions,meter,state,health,line}){
            x.Margin=new Thickness(0,4,0,4);
            if(x is Control c)c.Padding=new Thickness(6);
            p.Children.Add(x);
        }
        mode.SelectionChanged+=(_,_)=>RefreshDevices(false);
        refresh.Click+=(_,_)=>RefreshDevices(true);
        start.Click+=(_,_)=>{if(current!=null)Stop("已停止");else Begin(false);};
        missed.Click+=(_,_)=>{
            if(current==null||checking)return;
            long now=Now;
            Log.Write($"MISS_MARK id={++markers} elapsed_ms={now-began} packet={packets} signal_age_ms={(lastSignal==0?-1:now-lastSignal)} hit_age_ms={(lastHit==0?-1:now-lastHit)} relay={current.Relay} detail={detail.IsChecked}");
            state.Text=Log.Failed?"日志写入失败":$"已标记漏报 #{markers} · {DateTime.Now:HH:mm:ss} · 监听继续";
        };
        test.Click+=(_,_)=>Begin(true);
        mute.Click+=(_,_)=>{current?.Silence();mute.IsEnabled=false;state.Text="已重新静默";Log.Write(state.Text);};
        logs.Click+=(_,_)=>{
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Log.Folder){UseShellExecute=true});}
            catch(Exception e){state.Text=e.Message;}
        };
        Closed+=(_,_)=>Stop("关闭程序");
        timer.Tick+=(_,_)=>Tick();
        Log.Write("Radar 0.1.5 "+Environment.OSVersion);
        RefreshDevices(false);
        Loaded+=async(_,_)=>{
            start.IsEnabled=test.IsEnabled=false;
            state.Text="正在后台准备中文模型，可先设置关键词和设备…";
            try{
                await Task.Run(()=>{using var warm=new Engine();});
                state.Text="模型已就绪 · 可开始监听或自检";
            }catch(Exception ex){Log.Write(ex.ToString());state.Text="模型预加载失败，开始时将重试";}
            finally{start.IsEnabled=test.IsEnabled=true;}
        };
    }
    void RefreshDevices(bool preserve){
        try{
            int kind=mode.SelectedIndex;
            var old=preserve?source.SelectedItem as Device:null;
            var dest=sink.SelectedItem as Device;
            var outs=Device.List(NAudio.CoreAudioApi.DataFlow.Render);
            renders=outs;
            var ins=Device.List(NAudio.CoreAudioApi.DataFlow.Capture);
            var list=kind==0?outs:ins.Where(d=>Cable(d)==(kind==1)).ToArray();
            source.ItemsSource=list;
            source.SelectedItem=list.FirstOrDefault(d=>d.Id==old?.Id)??list.FirstOrDefault();
            var targets=outs.Where(d=>!Cable(d)).ToArray();
            sink.ItemsSource=targets;
            sink.SelectedItem=targets.FirstOrDefault(d=>d.Id==dest?.Id)??targets.FirstOrDefault();
            route.Visibility=kind==1?Visibility.Visible:Visibility.Collapsed;RouteHint();
            relay.IsEnabled=kind==1;
            relay.Visibility=kind==1?Visibility.Visible:Visibility.Collapsed;
            hint.Text=new[]{"选择正在播放声音的设备。采集该设备的全部声音，不会静音或转发。","选择虚拟麦克风不会自动更改会议的播放设备。","选择麦克风并说话。此模式不播放麦克风原声。"}[kind];
            state.Text=list.Length==0?"没有可用来源，请连接设备后刷新":"就绪 · 自检期间请播放语音或说话";
            health.Text=line.Text="";
        }catch(Exception e){Log.Write(e.ToString());state.Text="设备枚举失败 "+e.Message;}
    }
    static string Match(string s,string[] keys)=>keys.FirstOrDefault(k=>s.Contains(k,StringComparison.OrdinalIgnoreCase));
    void Begin(bool diag){
        var keys=words.Text.Split(new[]{',','，','、'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        var to=sink.SelectedItem as Device;
        if(source.SelectedItem is not Device from||(!diag&&(keys.Length==0||to==null))){
            state.Text="请选择来源，正式监听还需要关键词和提醒设备";return;
        }
        checking=diag;recognized=false;packets=0;peak=windowPeak=0;lastPacket=lastSignal=0;
        bool auto=mode.SelectedIndex==1&&relay.IsChecked==true,verbose=detail.IsChecked==true;
        keys=keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        counts.Clear();
        intervalPeak=0;intervalPackets=markers=0;maxGap=lastHit=0;
        var detector=new Detector(keys,new[]{0,5000,10000,30000}[delay.SelectedIndex]);
        Log.Write($"cooldown={delay.Text} level={level.Text} volume={gain.Value:F0}");
        string prev="";
        var s=current=new Session();
        Log.Write($"mode={mode.Text} check={diag} relay={auto} verbose={verbose} keys="+(verbose?string.Join(",",keys):keys.Length.ToString()));
        s.Error+=msg=>Dispatcher.InvokeAsync(()=>{if(current==s)Stop(msg);});
        s.Frame+=(value,text,end)=>Dispatcher.InvokeAsync(()=>{
            if(current!=s)return;
            long stamp=Now;
            if(packets==0)Log.Write($"FIRST_FRAME elapsed_ms={stamp-began}");
            else maxGap=Math.Max(maxGap,stamp-lastPacket);
            intervalPeak=Math.Max(intervalPeak,value);intervalPackets++;
            packets++;lastPacket=stamp;peak=Math.Max(peak,value);windowPeak=Math.Max(windowPeak,value);
            if(value>.003)lastSignal=Now;
            if(text.Length>0&&text!=prev){
                if(!recognized)Log.Write($"FIRST_TEXT elapsed_ms={stamp-began}");
                recognized=true;line.Text=text;
                if(verbose)Log.Write("ASR "+text);
            }
            prev=end?"":text;
            if(end)Log.Write("ASR_END");
            if(diag)return;
            var hits=detector.Update(text,end,Now);
            if(hits.Count==0)return;
            lastHit=Now;
            foreach(var h in hits){
                counts[h.key]=counts.GetValueOrDefault(h.key)+1;
                Log.Write($"MATCH {(verbose?h.key:"#"+Array.IndexOf(keys,h.key))} count={counts[h.key]} {(h.alert?"alert":"cooldown")}");
            }
            bool sound=hits.Any(h=>h.alert);
            if(sound){s.Relay=auto;mute.IsEnabled=auto;}
            state.Text="命中 "+string.Join("、",hits.Select(h=>h.key).Distinct())+(sound?" · 已提醒":" · 冷却中")+(s.Relay?" · 正在转发原声":"");
            Notify(text,sound);
            if(!sound&&popup==null){
                Log.Write("COOLDOWN visual only");
                Flash(true);
            }
        });
        try{
            probe.IsEnabled=false;
            if(mode.SelectedIndex==1&&paired!=null){
                try{cable=new CableMeter(from,paired);}catch(Exception err){Log.Write(err.ToString());}
            }
            s.Start(from,mode.SelectedIndex==0,diag?null:to);
            began=lastReport=Now;missed.IsEnabled=!diag;Log.Write("CAPTURE_READY");
            mode.IsEnabled=source.IsEnabled=sink.IsEnabled=words.IsEnabled=relay.IsEnabled=detail.IsEnabled=test.IsEnabled=refresh.IsEnabled=false;
            start.Content="停止";line.Text=health.Text="";
            state.Text=diag?"自检中，请播放语音或说话":"已开始监听"+(to.Muted?" · 提醒设备已静音":"");
            level.IsEnabled=delay.IsEnabled=false;timer.Start();
        }catch(Exception e){Log.Write(e.ToString());Stop("启动失败 "+e.Message+" "+e.InnerException?.Message);}
    }
    void Tick(){
        UpdateReminder();long elapsed=Now-began;
        meter.Value=Math.Clamp(1+Math.Log10(Math.Max(windowPeak,0.0001))/3,0,1);
        windowPeak=0;
        string reason=packets==0?"未收到数据，请检查播放设备或录音权限":
            lastSignal==0?"收到数据但电平过低，请检查静音和路由":
            Now-lastPacket>3000?"数据已中断或播放已暂停":
            Now-lastSignal>3000?"目前无明显信号":recognized?"已识别语音":"有信号，尚无转写";
        if(cable!=null){
            try{
                cable.Sample();
                if(cable.Warning!="")reason=cable.Warning;
                else if(packets>0&&elapsed>1500&&(lastSignal==0||Now-lastSignal>3000))
                    reason=cable.Peak>.003?"虚拟扬声器有信号，录音端过低，请检查配对与输入音量":$"虚拟扬声器暂无明显信号。若正在播放，请将该应用输出改为 {paired}";
            }catch(Exception err){Log.Write(err.ToString());cable.Dispose();cable=null;}
        }
        health.Text=$"{reason} · {packets} 包 · 峰值 {peak:P1}"+(Log.Failed?" · 日志写入失败":"");
        if(Now-lastReport>=3000)ReportWindow();
        if(checking){
            state.Text=$"自检中 · 剩余 {Math.Max(0,8-elapsed/1000)} 秒，请播放语音或说话";
            if(elapsed>=8000)Stop("自检结束 · "+(recognized?"成功识别语音":peak>.003?"收到声音，未识别到语音":reason));
        }
    }
    void ReportWindow(){
        long now=Now;
        Log.Write($"WINDOW elapsed_ms={now-began} duration_ms={now-lastReport} packets={intervalPackets} peak={intervalPeak:F5} ui_max_gap_ms={maxGap} last_frame_age_ms={now-(lastPacket==0?began:lastPacket)} relay={current?.Relay}");
        cable?.Report(intervalPeak);
        intervalPackets=0;intervalPeak=0;maxGap=0;lastReport=now;
    }
    void Stop(string message){
        if(timer.IsEnabled)ReportWindow();
        cable?.Dispose();cable=null;probe.IsEnabled=paired!=null;
        missed.IsEnabled=false;
        Dismiss("停止监听");Flash(false);level.IsEnabled=delay.IsEnabled=true;timer.Stop();var old=current;current=null;old?.Dispose();
        Log.Write($"{message} packets={packets} peak={peak:F4} recognized={recognized}");
        state.Text=message;meter.Value=0;start.Content="开始监听";mute.IsEnabled=false;
        mode.IsEnabled=source.IsEnabled=sink.IsEnabled=words.IsEnabled=detail.IsEnabled=test.IsEnabled=refresh.IsEnabled=true;
        relay.IsEnabled=mode.SelectedIndex==1;
        if(!checking)line.Text="";
    }
    [STAThread] static int Main(string[] args){
#if PORTABLE
        try{
            string home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MeetingRadar","0.1.5");
            Directory.CreateDirectory(Path.Combine(home,"model"));
            Directory.SetCurrentDirectory(home);
            foreach(string name in new[]{"model.int8.onnx","tokens.txt"}){
                string path=Path.Combine("model",name);
                using var data=typeof(Radar).Assembly.GetManifestResourceStream(name)??throw new IOException(name);
                if(File.Exists(path)&&new FileInfo(path).Length==data.Length)continue;
                string temp=path+"."+Guid.NewGuid()+".tmp";
                using(var file=File.Create(temp))data.CopyTo(file);
                File.Move(temp,path,true);
            }
        }catch(Exception err){MessageBox.Show("模型准备失败 "+err.Message);return 2;}
#else
        var root=new DirectoryInfo(AppContext.BaseDirectory); while(root!=null&&!Directory.Exists(Path.Combine(root.FullName,"model")))root=root.Parent; if(root==null){MessageBox.Show("缺少 model 目录");return 2;} Directory.SetCurrentDirectory(root.FullName);
#endif
        if(args.Length==0)return new Application().Run(new Radar());
        if(args[0]=="--probe-cable"){
            var input=Device.List(NAudio.CoreAudioApi.DataFlow.Capture).Single(d=>d.Name.Contains("VB-Audio Cable A"));
            var pair=CableMeter.Pair(input,Device.List(NAudio.CoreAudioApi.DataFlow.Render));
            return pair!=null&&CableMeter.Probe(input,pair).GetAwaiter().GetResult()?0:1;
        }
        if(args[0]=="--benchmark")return Verify.Benchmark();
        if(args[0]=="--regression")return Detector.Test(args.Contains("--audio"));
        if(args[0]=="--verify-cable")return Verify.Run();
        var inputs=Device.List(NAudio.CoreAudioApi.DataFlow.Capture);
        var outputs=Device.List(NAudio.CoreAudioApi.DataFlow.Render);
        using var log=new StreamWriter("test.log");
        log.WriteLine(string.Join("\n",inputs.Concat(outputs)));log.Flush();
        if(args[0]=="devices")return 0;
        using var e=new Engine();
        using var w=new AudioFileReader(args[0]);
        if(w.WaveFormat.SampleRate!=16000||w.WaveFormat.Channels!=1)return 2;
        var b=new float[1280];int n;string prev="";bool hit=false;
        while((n=w.Read(b,0,b.Length))>0||w.Position==w.Length){
            var (t,_)=e.Feed(n>0?b[..n]:new float[16000]);
            if(t!=prev)log.WriteLine(prev=t);
            if(args.Length>1&&Match(t,args[1..])!=null)hit=true;
            if(n==0)break;
        }
        log.WriteLine("hit="+hit);return hit?0:1;
    }
}

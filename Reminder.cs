using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Runtime.InteropServices;
using System.Windows.Interop;

partial class Radar {
    readonly ComboBox level=new(){ItemsSource=new[]{"轻度 · 1 轮","标准 · 最多 3 轮","强烈 · 最多 5 轮"},SelectedIndex=1};
    readonly Slider gain=new(){Maximum=100,Value=55,Width=112,VerticalAlignment=VerticalAlignment.Center};
    readonly Button preview=new(){Content="试听",Padding=new Thickness(8,3,8,3)};
    readonly ComboBox delay=new(){ItemsSource=new[]{"不冷却","5 秒","10 秒","30 秒"},SelectedIndex=1};
    Window popup;
    TextBlock headline,context;
    readonly Dictionary<string,int> counts=new();
    int rounds;
    long next,expires;
    [StructLayout(LayoutKind.Sequential)] struct FlashInfo {public uint size;public IntPtr hwnd;public uint flags,count,timeout;}
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FlashInfo info);
    void Flash(bool on){
        var f=new FlashInfo{size=(uint)Marshal.SizeOf<FlashInfo>(),hwnd=new WindowInteropHelper(this).Handle,flags=on?2u:0u,count=4};
        FlashWindowEx(ref f);
    }
    WrapPanel Options(){
        var panel=new WrapPanel();
        foreach(var e in new FrameworkElement[]{level,new TextBlock{Text="音量"},gain,preview,new TextBlock{Text="冷却"},delay}){
            e.Margin=new Thickness(3);e.VerticalAlignment=VerticalAlignment.Center;panel.Children.Add(e);
        }
        preview.Click+=async(_,_)=>{
            if(sink.SelectedItem is not Device dst)return;
            preview.IsEnabled=false;
            try{Log.Write($"preview {dst} level={level.SelectedIndex} volume={gain.Value:F0}");await Chime.Preview(dst,level.SelectedIndex,gain.Value/100);}
            catch(Exception ex){Log.Write(ex.ToString());state.Text="试听失败 "+ex.Message;}
            finally{preview.IsEnabled=true;}
        };
        return panel;
    }
    void Ring(){
        int idx=level.SelectedIndex;
        current.Alert(idx,gain.Value/100);
        next=Now+(idx==2?5000:4500);
        Log.Write($"RING round={++rounds} level={idx} volume={gain.Value:F0}");
    }
    void Notify(string text,bool sound){
        if(popup==null&&!sound)return;
        if(popup==null){
            headline=new TextBlock{FontSize=24,FontWeight=FontWeights.Bold,TextWrapping=TextWrapping.Wrap};
            context=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=16,Margin=new Thickness(0,16,0,16)};
            var ok=new Button{Content="我知道了 · 停止提醒",Padding=new Thickness(10),IsDefault=true};
            var panel=new StackPanel{Margin=new Thickness(22)};
            panel.Children.Add(headline);panel.Children.Add(context);panel.Children.Add(ok);
            popup=new Window{Title="会议雷达 · 关键词提醒",Topmost=true,Width=450,SizeToContent=SizeToContent.Height,MaxHeight=460,Background=Brushes.LemonChiffon,WindowStartupLocation=WindowStartupLocation.CenterScreen,Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
            ok.Click+=(_,_)=>Dismiss("确认");
            popup.Closed+=(_,_)=>{popup=null;current?.CancelAlert();Flash(false);Log.Write("提醒窗口关闭，停止响铃");};
            if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
            popup.Show();
        }
        headline.Text=string.Join("  ",counts.Select(k=>$"{k.Key} × {k.Value}"))+"（本次监听）";
        context.Text=text.Length>105?"…"+text[^105..]:text;
        if(!sound)return;
        popup.Activate();
        int idx=level.SelectedIndex;
        expires=idx==2?long.MaxValue:Now+(idx==0?3000:11000);
        rounds=0;Ring();if(idx>0)Flash(true);
    }
    void Dismiss(string why){
        if(popup==null)return;
        Log.Write("DISMISS "+why);popup.Close();
    }
    void UpdateReminder(){
        if(popup==null)return;
        if(Now>=expires)Dismiss("超时");
        else if(Now>=next&&rounds<1+2*level.SelectedIndex)Ring();
    }
}

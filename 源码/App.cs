using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.IO;

partial class PanelApp {
    Window win;
    CancellationTokenSource cts;
    Report result;
    string error="", chosen="", stamp="", source="";
    int tab;
    string[] names={"相机与灵巧手","其他部件","主机信息","日志"};
    Dictionary<string,Border> displayed=new Dictionary<string,Border>();
    static Color C(string hex){return (Color)ColorConverter.ConvertFromString(hex);}
    static SolidColorBrush B(string hex){return new SolidColorBrush(C(hex));}
    T Get<T>(string name) where T:class { return win.FindName(name) as T; }
    static string Hue(string s){
        switch(s){case "ok":return "#059572";case "bad":return "#D64552";case "warn":return "#C67912";
            case "busy":return "#2169E6";case "unknown":return "#77869C";default:return "#91A4BC";}
    }
    static string Tint(string s){
        switch(s){case "ok":return "#E2F7F0";case "bad":return "#FDECEE";case "warn":return "#FFF3DC";case "busy":return "#E9F2FF";default:return "#EEF3F9";}
    }
    static string Title(string s){
        switch(s){case "ok":return "正常";case "bad":return "异常";case "warn":return "注意";case "unknown":return "无法判断";case "busy":return "查询中";default:return "待查询";}
    }
    static TextBlock Label(string title,string color,double size){
        return new TextBlock{Text=title,Foreground=B(color),FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static StackPanel Tag(string s,string text){
        var panel=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        panel.Children.Add(new Ellipse{Height=7,Width=7,Margin=new Thickness(0,0,6,0),Fill=B(Hue(s))});
        panel.Children.Add(Label(text,s=="idle"?"#627891":Hue(s),12));
        return panel;
    }
    static Item[] Idle(){
        return new[]{new Item("host","主控电脑"),new Item("battery","电池 BMS"),
            new Item("net","有线网络"),new Item("mocap","动捕数据"),
            new Item("la","左臂关节"),new Item("ra","右臂关节"),new Item("waist","腰部关节"),new Item("ll","左腿关节"),new Item("rl","右腿关节")};
    }
    void State(string s,string title){
        Get<Border>("StateBox").Background=B(Tint(s));
        Get<Ellipse>("Led").Fill=B(Hue(s));
        Get<TextBlock>("State").Text=title;
        Get<TextBlock>("State").Foreground=B(s=="idle"?"#50637D":Hue(s));
    }
    void Log(string text) {
        var logs=Get<TextBox>("Logs");
        logs.AppendText(DateTime.Now.ToString("HH:mm:ss")+"  "+text+"\n\n");logs.ScrollToEnd();
    }
    void SelectPart(string key) {
        chosen=key;tab=IsCamera(key)||IsHand(key)?0:1;Render();
        Border row;
        if(displayed.TryGetValue(key,out row)){
            Get<ScrollViewer>("Viewer").UpdateLayout();
            row.BringIntoView();
        }
    }
    void Render() {
        var rows=result==null?Idle():result.rows.Where(i=>!Inventory(i) && !IsHand(i.key)).ToArray();
        var cams=Cameras();
        foreach(var pair in markers){
            var group=cams.Concat(Hands()).Concat(rows).Where(i=>i.key==pair.Key);
            var state=group.Select(i=>i.state).OrderBy(s=>Array.IndexOf(new[]{"bad","warn","unknown","ok","idle"},s)).FirstOrDefault();
            pair.Value.Fill=B(Hue(state));
            pair.Value.ToolTip=String.Join("\n",group.Select(i=>i.label+"  ·  "+Title(i.state)));
        }
        var tabs=Get<StackPanel>("Tabs");
        for(int i=0;i<names.Length;i++){
            var line=(Border)tabs.Children[i];
            var btn=(Button)line.Child;
            btn.Foreground=B(i==tab?"#165FEA":"#5D708A");btn.FontWeight=i==tab?FontWeights.Bold:FontWeights.Normal;
            line.BorderBrush=i==tab?B("#2169E6"):Brushes.Transparent;
        }
        var summary=Get<TextBlock>("Summary");
        bool fail=error.Length>0;
        Get<Border>("SummaryBar").Background=B(fail?"#FFF1F2":"#F5F8FD");
        summary.Foreground=B(fail?"#BE3347":"#526B8B");
        summary.Text=fail?error:cts!=null?"正在连接并读取设备信息…":result==null?"请确认机器人地址和登录信息，然后点击「查询」。":
            tab==2?source+"    ·    "+stamp:tab==3?"本次查询记录":"已判断 "+rows.Count(i=>i.state!="unknown")+" / "+rows.Length+" 项     "+String.Join("     ",new[]{"ok","bad","warn"}.Select(s=>Title(s)+" "+rows.Count(i=>i.state==s)));
        Get<TextBox>("Logs").Visibility=tab==3?Visibility.Visible:Visibility.Collapsed;
        var view=Get<ScrollViewer>("Viewer");
        view.Visibility=tab==3?Visibility.Collapsed:Visibility.Visible;
        view.ScrollToTop();
        var list=Get<StackPanel>("List");
        list.Children.Clear();displayed.Clear();
        if(tab==0){CameraView(list,cams);return;}
        if(tab==3)return;
        if(tab==2 && result==null) {
            var msg=Label("查询成功后显示主机型号、系统资源和设备信息。","#73869F",13);
            msg.Margin=new Thickness(18,25,10,0);list.Children.Add(msg);return;
        }
        var missing=new StackPanel();
        foreach(var item in (tab==1?rows:result.info)){
            bool unavailable=tab==1 && item.state=="unknown";
            bool highlight=tab==1 && item.key==chosen;
            var row=new Border{Background=highlight?B("#E9F2FF"):Brushes.White,BorderBrush=B("#EDF1F6"),BorderThickness=new Thickness(0,0,0,1),MinHeight=40,Padding=new Thickness(17,6,14,6)};
            var dock=new DockPanel();
            var name=Label(item.label,"#243D5A",13);name.Width=tab==1?119:127;name.FontWeight=FontWeights.Medium;
            dock.Children.Add(name);
            if(tab==1) {
                var state=result==null && cts!=null?"busy":item.state;
                if(!unavailable){
                    var badge=new Border{Background=B(Tint(state)),CornerRadius=new CornerRadius(5),Width=73,Height=24,VerticalAlignment=VerticalAlignment.Center,Child=Tag(state,Title(state))};
                    dock.Children.Add(badge);
                }
                displayed[item.key]=row;
            }
            var detail=Label(item.detail,"#596F8B",13);
            detail.TextWrapping=TextWrapping.Wrap;detail.Margin=new Thickness(16,0,0,0);
            dock.Children.Add(detail);
            row.Child=dock;(unavailable?missing:list).Children.Add(row);
        }
        if(missing.Children.Count>0){
            var heading=Label("无法判断的项目（"+missing.Children.Count+"）  ·  查看原因","#526B8B",13);
            heading.FontWeight=FontWeights.SemiBold;
            var more=new Expander{Header=heading,Content=missing,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                IsExpanded=rows.Any(i=>i.key==chosen && i.state=="unknown"),Padding=new Thickness(10,9,10,9)};
            list.Children.Add(more);
            var note=Label("这些项目缺少可用的状态信息，不计入异常。","#60748F",12);
            note.Margin=new Thickness(17,4,12,12);note.TextWrapping=TextWrapping.Wrap;
            list.Children.Add(note);
        }
    }
    void Reset(){
        if(cts!=null)return;
        result=null;chosen="";error="";stamp="";leftPort=rightPort="";
        Get<Button>("Copy").IsEnabled=false;
        Get<TextBlock>("Time").Text="上次查询   —";
        Get<TextBox>("Logs").Text="等待查询…\n";
        State("idle","尚未查询");ShowAddresses();Render();
    }
    async void Query(){
        if(cts!=null){cts.Cancel();return;}
        if(updating)return;
        Get<Button>("CheckUpdate").IsEnabled=false;
        cts=new CancellationTokenSource();
        var token=cts.Token;
        var host=Get<TextBox>("Host");var user=Get<TextBox>("User");var pass=Get<PasswordBox>("Pass");
        var suit=Get<TextBox>("SuitIP");var model=Get<ComboBox>("Model");
        string modelCode=new[]{"auto","G1","O1"}[model.SelectedIndex];
        string address=host.Text.Trim(),account=user.Text.Trim(),secret=pass.Password;
        source=account+"@"+address;
        tab=0;error="";chosen="";result=null;leftPort=rightPort="";
        host.IsEnabled=user.IsEnabled=pass.IsEnabled=model.IsEnabled=suit.IsEnabled=Get<Button>("Copy").IsEnabled=false;
        Get<TextBlock>("QueryText").Text="取消";Get<FrameworkElement>("Search").Visibility=Visibility.Collapsed;
        Get<TextBlock>("Time").Text="正在查询…";Get<TextBox>("Logs").Clear();
        string suitIP=ResolveSuit();
        State("busy","查询中");ShowAddresses();Render();
        ShowSuit("检查中");
        var checkSuit=TestSuit(suitIP);
        try {
            result=await Task.Run(()=>Connection.Query(address,account,secret,token,s=>win.Dispatcher.BeginInvoke(new Action(()=>Log(s))),modelCode));
            token.ThrowIfCancellationRequested();
            LoadPorts(address);
            SaveProfile(address,account);
            Log("已读取设备信息。标为「无法判断」的项目不计入异常。");
            foreach(var i in result.rows) Log(i.label+"  "+Title(i.state)+"   "+i.detail);
        } catch(Exception ex){
            result=null;
            error=token.IsCancellationRequested?"已取消本次查询。":ex.Message;
            State(token.IsCancellationRequested?"idle":"bad",token.IsCancellationRequested?"已取消":"硬件查询失败");
            Log(error);
        }
        secret=null;
        var suitState=await checkSuit;
        if(token.IsCancellationRequested){
            result=null;error="已取消本次查询。";State("idle","已取消");
        }
        tab=0;
        stamp=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        cts.Dispose();cts=null;Get<Button>("CheckUpdate").IsEnabled=true;
        host.IsEnabled=user.IsEnabled=pass.IsEnabled=model.IsEnabled=suit.IsEnabled=Get<Button>("Copy").IsEnabled=true;
        Get<TextBlock>("Time").Text="上次查询   "+stamp;
        Get<TextBlock>("QueryText").Text="查询";Get<FrameworkElement>("Search").Visibility=Visibility.Visible;
        ShowAddresses();ShowSuit(token.IsCancellationRequested?"已取消":suitState);Log(AddressReport());Render();
    }
    Action<string> setClipboardText=Clipboard.SetText;
    async void CopyText(Button button,string text,string label){
        try {setClipboardText(text);button.Content="已复制";}
        catch {button.Content="复制失败";}
        await Task.Delay(1500);
        button.Content=label;
    }
    void Copy(){
        string text=win.Title+"   "+stamp+"   "+source+"\n"+AddressReport()+"\n";
        if(result==null) text+=Get<TextBox>("Logs").Text;
        else text+=String.Join("\n",Cameras().Select(i=>i.label+"   "+CameraTitle(i)+"   "+i.detail))+"\n"+
            String.Join("\n",result.rows.Where(i=>!Inventory(i)).Select(i=>i.label+"   "+Title(i.state)+"   "+i.detail))+"\n\n"+String.Join("\n",result.info.Select(i=>i.label+"   "+i.detail));
        CopyText(Get<Button>("Copy"),text,"复制报告");
    }
    void Init(){
        win=(Window)XamlReader.Parse(Connection.Resource("Main.xaml"));
        for(int i=0;i<names.Length;i++){
            int n=i;
            var btn=new Button{Content=names[n],FontSize=14,Padding=new Thickness(10,1,10,0)};
            btn.Click+=(s,e)=>{tab=n;chosen="";Render();};
            Get<StackPanel>("Tabs").Children.Add(new Border{Child=btn,BorderThickness=new Thickness(0,0,0,3),Margin=new Thickness(0,0,4,0)});
        }
        foreach(string s in new[]{"ok","warn","bad","unknown"}){
            var t=Tag(s,Title(s));t.Margin=new Thickness(8,0,8,0);
            Get<StackPanel>("Legend").Children.Add(t);
        }
        SetupUpdates();
        LoadProfile();LoadStation();
        DrawRobot();
        Reset();
        Get<Button>("Query").Click+=(s,e)=>Query();
        Get<Button>("Copy").Click+=(s,e)=>Copy();
        var copyUrl=Get<Button>("CopyLanUrl");
        copyUrl.Click+=(s,e)=>CopyText(copyUrl,Get<TextBox>("LanUrl").Text,"复制");
        Get<TextBox>("Host").TextChanged+=(s,e)=>{Get<PasswordBox>("Pass").Clear(); Reset();};
        Get<TextBox>("User").TextChanged+=(s,e)=>{Get<PasswordBox>("Pass").Clear(); Reset();};
        Get<ComboBox>("Model").SelectionChanged+=(s,e)=>Reset();
        Get<TextBox>("SuitIP").TextChanged+=(s,e)=>SuitEdited();
        Get<PasswordBox>("Pass").PasswordChanged+=(s,e)=>{if(result!=null||error!="") Reset();};
        win.Closing+=(s,e)=>{if(cts!=null)cts.Cancel();};
    }
#if PREVIEW
    void Preview(){
        var root=(Grid)win.Content;
        root.Background=win.Background;
        win.Content=null;
        root.Resources=win.Resources;
        TextElementHost(root);
        root.Measure(new Size(1024,727));
        root.Arrange(new Rect(0,0,1024,727));
        root.UpdateLayout();
        var bmp=new RenderTargetBitmap(1024,727,96,96,PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var output=File.Create("preview.png")) enc.Save(output);
        var icon=new RenderTargetBitmap(76,76,192,192,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen()) dc.DrawRectangle(new VisualBrush(Get<Border>("Logo")),null,new Rect(0,0,38,38));
        icon.Render(drawing);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(icon));
        using(var buffer=new MemoryStream())
        using(var writer=new BinaryWriter(File.Create("Robot.ico"))){
            png.Save(buffer);
            writer.Write(new byte[]{0,0,1,0,1,0,76,76,0,0,1,0,32,0});
            writer.Write((int)buffer.Length);writer.Write(22);writer.Write(buffer.ToArray());
        }
    }
    void TextElementHost(Grid root){
        System.Windows.Documents.TextElement.SetFontFamily(root,win.FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(root,win.FontSize);
        System.Windows.Documents.TextElement.SetForeground(root,win.Foreground);
        TextOptions.SetTextFormattingMode(root,TextFormattingMode.Display);
    }
#endif
    [STAThread] public static int Main(string[] args){
        if(Environment.GetEnvironmentVariable("WLR_ASK")!=null) return Connection.Answer(args);
        try {
            var app=new Application();
            var ui=new PanelApp();ui.Init();
#if PREVIEW
            ui.Preview();return 0;
#else
            return app.Run(ui.win);
#endif
        }catch(Exception ex){
#if PREVIEW
            Console.WriteLine(ex);
#else
            MessageBox.Show(ex.Message,"机器人一键检查");
#endif
            return 1;
        }
    }
}

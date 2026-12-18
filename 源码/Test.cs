using System;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
partial class PanelApp {
    void TestSuitDetection(){
        var now=new DateTime(2026,12,18,10,19,15);
        string heart="[2026-12-18 10:19:11.989] [libwr.json-inputport] [trace] [192.0.2.1<-192.0.2.43] "+
            "{\"cmdName\":\"heart\",\"cmdType\":\"notify\",\"sendRole\":\"hub\"}\n";
        Func<string,string> parse=s=>FindHub(new System.IO.StringReader(s),now);
        if(parse(heart+heart)!="192.0.2.43" || parse(heart.Replace("10:19","10:18"))!="" ||
            parse(heart+heart.Replace(".43]",".44]"))!="" || parse(heart.Replace("<-","->"))!="" ||
            parse(heart.Replace("hub","master"))!="" || parse(heart.Replace(".43]",".999]"))!="" ||
            parse(heart.Replace("10:19","10:20"))!="" || parse(heart.TrimEnd().TrimEnd('}'))!="")
            throw new Exception("receiver heartbeat filtering");
        savedSuit="192.0.2.53";
        var box=Get<TextBox>("SuitIP");
        FillSuit(parse(heart));
        if(box.Text!="192.0.2.43" || manualSuit)throw new Exception("automatic receiver");
        FillSuit("");
        if(box.Text!=savedSuit)throw new Exception("manual fallback");
        box.Text="192.0.2.33";
        FillSuit(parse(heart));
        if(box.Text!="192.0.2.33")throw new Exception("manual override");
        box.Clear();
        FillSuit(parse(heart));
        if(box.Text!="192.0.2.43" || manualSuit)throw new Exception("restore automatic receiver");
        FillSuit("");
        Console.WriteLine("PASS: receiver IP, freshness, ambiguity, fallback and manual override.");
    }
    public void TestWindow(){
        Init();
        if(win.Title!="机器人一键检查")throw new Exception("window title");
        string copied=null;
        setClipboardText=value=>copied=value;
        var url=Get<TextBox>("LanUrl");
        var copyUrl=Get<Button>("CopyLanUrl");
        if(!url.IsReadOnly || !copyUrl.IsEnabled || !String.IsNullOrEmpty(Get<TextBox>("Host").Text))
            throw new Exception("LAN address must be available before query");
        copyUrl.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(copied!="https://10.28.2.111:8843/" || copied!=url.Text || (string)copyUrl.Content!="已复制")
            throw new Exception("LAN URL copy failed");
        Console.WriteLine("PASS: LAN URL copy before first query, exact HTTPS address and feedback.");
        TestSuitDetection();
        if(!Get<TextBlock>("AppVersion").Text.StartsWith("v"+Updates.Current) || Get<Button>("CheckUpdate")==null)throw new Exception("update button");
        var sample=new byte[]{1,2,3};
        var meta="{\"tag_name\":\"v9.10.0\",\"assets\":[{\"name\":\"WLRobot.exe\",\"size\":3,\"digest\":\"sha256:"+Updates.Digest(sample)+"\"}]}";
        var release=Updates.Parse(meta);
        Updates.Verify(release,sample);
        string feed="<feed xmlns='http://www.w3.org/2005/Atom'><entry><link rel='alternate' href='https://github.com/"+Updates.Repo+"/releases/tag/v9.10.0'/><content>&lt;p&gt;说明&lt;/p&gt;&lt;p&gt;SHA256: "+Updates.Digest(sample)+" (3 bytes)&lt;/p&gt;</content></entry></feed>";
        var alternate=Updates.FromFeed(feed);
        Updates.Verify(alternate,sample);
        if(alternate.body!="说明")throw new Exception("unexpected feed notes");
        try{Updates.FromFeed(feed.Replace(Updates.Repo,"unknown/repo"));throw new Exception("foreign release");}catch(System.IO.InvalidDataException){}
        try{Updates.Verify(release,new byte[]{1,2,4});throw new Exception("bad digest accepted");}catch(System.IO.InvalidDataException){}
        try{Updates.Parse(meta.Replace("sha256:",""));throw new Exception("missing digest accepted");}catch(System.IO.InvalidDataException){}
        try{Updates.Parse(meta.Replace("v9.10.0","v9.10.0/other"));throw new Exception("bad tag accepted");}catch(System.IO.InvalidDataException){}
        if(Updates.Parse("{\"tag_name\":\"v"+Updates.Current+"\"}").Version!=Updates.Current)throw new Exception("current version");
        Console.WriteLine("PASS: version label, releases, checksum, invalid tags and current version.");
        win.ShowActivated=false;
        win.ShowInTaskbar=false;
        win.Opacity=0;
        win.Show();
        Get<TextBox>("Host").Text="127.0.0.1:22472";
        Get<TextBox>("User").Text="robot";
        Get<PasswordBox>("Pass").Password="Test-WLR-823";
        Get<Button>("Query").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(cts==null) throw new Exception("query did not start");
        while(cts!=null){
            win.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
            Thread.Sleep(20);
        }
        if(result==null || result.rows[0].detail!="TestOK")throw new Exception(error+Get<TextBox>("Logs").Text);
        if(Get<TextBox>("Logs").Text.Contains("Test-WLR-823"))throw new Exception("secret in log");
        if(Cameras()[0].state!="ok" || Cameras()[1].state!="unknown")throw new Exception("initial mapping");
        var before=result.rows;
        var model=result.info.First(i=>i.label=="机器人机型");
        var others=before.Where(i=>!i.key.StartsWith("usb:")).ToArray();
        var l=new Item("usb:2-2.1.3","USB Camera"){state="ok",detail="video8"};
        var r=new Item("usb:2-2.1.1","USB Camera"){state="ok",detail="video6"};
        result.rows=others.Concat(new[]{l}).ToArray();
        LoadPorts("fixture");
        if(Cameras()[1].state!="ok" || Cameras()[2].state!="bad" || !Cameras()[2].detail.Contains("推断"))throw new Exception("G1 left only");
        leftPort=l.key;rightPort="";MatchLayout();
        if(autoLeft || !autoRight || rightPort!=r.key)throw new Exception("partial manual mapping");
        rightPort=l.key;leftPort="";MatchLayout();
        if(leftPort!="" || autoRight)throw new Exception("manual conflict");
        result.rows=others.Concat(new[]{r}).ToArray();
        LoadPorts("fixture");
        if(Cameras()[1].state!="bad" || Cameras()[2].state!="ok")throw new Exception("G1 right only");
        result.rows=others.Concat(new[]{r,l}).ToArray();
        LoadPorts("fixture");
        if(leftPort!=l.key || rightPort!=r.key)throw new Exception("G1 order");
        model.detail="西湖 O1";LoadPorts("fixture");
        if(leftPort!="" || rightPort!="")throw new Exception("G1 rule applied to O1");
        model.detail="宇树 G1";
        result.rows=before;LoadPorts("fixture");Render();
        if(!Get<TextBlock>("RobotIP").Text.Contains("198.51.100.2") || Get<TextBlock>("RobotLabel").Text!="宇树 G1")throw new Exception("network and model");
        if(IsAddress("255.255.255.255") || IsAddress("bad") || !IsAddress("192.0.2.8"))throw new Exception("invalid suit IP");
        SelectPart("leftHand");
        if(tab!=0 || !displayed.ContainsKey("leftHand") || Hands()[0].state!="bad" || Hands()[1].state!="ok")throw new Exception("hands");
        var leftChoice=((Grid)displayed["leftCam"].Child).Children.OfType<ComboBox>().First();
        leftChoice.SelectedIndex=1;
        BindPort(false,leftPort);
        if(leftPort!="usb:1-3.4" || rightPort!="")throw new Exception("duplicate binding");
        BindPort(false,"usb:1-3.3");
        RememberLayout();
        try{
            leftPort=rightPort="";MatchLayout();
            if(!autoLeft || !autoRight || leftPort!="usb:1-3.4" || rightPort!="usb:1-3.3")throw new Exception("reuse new wiring");
            leftPort=rightPort="";result.rows=others.Concat(new[]{l,before[3]}).ToArray();
            MatchLayout();
            if(autoLeft || autoRight)throw new Exception("mixed layout");
            leftPort=l.key;rightPort=before[3].key;RememberLayout();
            result.rows=others.Concat(new[]{l}).ToArray();
            leftPort=rightPort="";MatchLayout();
            if(autoLeft || autoRight)throw new Exception("ambiguous wiring");
        }finally{System.IO.File.Delete(wiringFile);result.rows=before;}
        Console.WriteLine("PASS: G1 automatic wrist labels, manual override, model isolation, layout reuse and ambiguity.");
        leftPort=rightPort="";
        LoadPorts("127.0.0.1:22472");
        if(Cameras().Any(i=>i.state!="ok") || !Cameras()[1].detail.Contains("video6"))throw new Exception("save mapping");
        result.rows=result.rows.Where(i=>i.key!=leftPort).ToArray();
        SelectPart("leftCam");
        if(Cameras()[1].state!="bad" || Cameras()[2].state!="ok" || tab!=0)throw new Exception("missing hand");
        if(markers["leftCam"]==markers["leftHand"] || Cameras()[1].label!="左腕摄像头")throw new Exception("wrist marker");
        Console.WriteLine("PASS: position mapping, persistence, duplicate rejection and disconnected left camera.");
        SelectPart("host");
        result.rows=result.rows.Concat(new[]{new Item("la","左臂关节"){state="unknown",detail="无反馈"}}).ToArray();
        tab=1;Render();
        if(Get<StackPanel>("List").Children.OfType<Expander>().Single().IsExpanded ||
           !Get<TextBlock>("Summary").Text.Contains("异常 0"))throw new Exception("unknown grouping");
        SelectPart("la");
        if(!Get<StackPanel>("List").Children.OfType<Expander>().Single().IsExpanded)throw new Exception("locate unknown");
        Console.WriteLine("PASS: unknown items separate from failures and expand on selection.");
        tab=2;Render();
        tab=3;Render();
        Get<ComboBox>("Model").SelectedIndex=2;
        if(result!=null || Get<TextBlock>("RobotLabel").Text=="宇树 G1")throw new Exception("model reset");
        Get<TextBox>("Host").Text="bad host";
        if(result!=null || Get<PasswordBox>("Pass").Password.Length!=0)throw new Exception("old values");
        Query();
        while(cts!=null){
            win.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
            Thread.Sleep(20);
        }
        if(result!=null || error=="")throw new Exception("validation missing");
        win.Close();
    }
}
class Test {
    [STAThread] public static int Main(string[] args){
        if(args.Length>0) return Connection.Answer(args);
        try {
            var app=new Application();
            Exception failure=null;
            app.Dispatcher.BeginInvoke(new Action(()=>{
                try{new PanelApp().TestWindow();}
                catch(Exception ex){failure=ex;}
                finally{app.Shutdown();}
            }));
            app.Run();
            if(failure!=null)throw failure;
            Console.WriteLine("PASS: WPF query, SSH password, response, tabs, address reset, invalid address.");
            return 0;
        } catch(Exception ex){Console.WriteLine(ex);return 2;}
    }
}

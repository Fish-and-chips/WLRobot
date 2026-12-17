using System;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
partial class PanelApp {
    public void TestWindow(){
        Init();
        if(Get<TextBlock>("AppVersion").Text!="v"+Updates.Current || Get<Button>("CheckUpdate")==null)throw new Exception("update button");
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
        var leftChoice=((Grid)displayed["leftCam"].Child).Children.OfType<ComboBox>().First();
        leftChoice.SelectedIndex=1;
        BindPort(false,leftPort);
        if(leftPort!="usb:1-3.4" || rightPort!="")throw new Exception("duplicate binding");
        BindPort(false,"usb:1-3.3");
        leftPort=rightPort="";
        LoadPorts("127.0.0.1:22472");
        if(Cameras().Any(i=>i.state!="ok") || !Cameras()[1].detail.Contains("video6"))throw new Exception("save mapping");
        result.rows=result.rows.Where(i=>i.key!=leftPort).ToArray();
        SelectPart("leftCam");
        if(Cameras()[1].state!="bad" || Cameras()[2].state!="ok" || tab!=0)throw new Exception("missing hand");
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

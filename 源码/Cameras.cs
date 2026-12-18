using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

partial class PanelApp {
    string leftPort="",rightPort="",mapFile="";
    string saveError="";
    string Field(string name){
        return result==null?null:result.info.Where(i=>i.label==name).Select(i=>i.detail).FirstOrDefault();
    }
    static bool IsCamera(string k){return k=="depth" || k=="leftCam" || k=="rightCam";}
    static bool IsHand(string k){return k=="leftHand" || k=="rightHand";}
    Item[] Hands(){
        return new[]{"leftHand","rightHand"}.Select(k=>{
            var actual=result==null?null:result.rows.FirstOrDefault(i=>i.key==k);
            if(actual!=null)return actual;
            return new Item(k,k=="leftHand"?"左灵巧手":"右灵巧手"){
                state=result==null && error==""?"idle":"unknown",
                detail=cts!=null?"正在读取驱动状态…":result==null && error==""?"查询后显示独立反馈":"未读取到手部反馈"};
        }).ToArray();
    }
    static bool Inventory(Item i){return i.key=="usbscan" || i.key=="depth" || i.key.StartsWith("usb:");}
    Item[] Usb(){return result==null?new Item[0]:result.rows.Where(r=>r.key.StartsWith("usb:")).ToArray();}
    bool Scanned(){return result!=null && result.rows.Any(i=>i.key=="usbscan" && i.state=="ok");}
    static string Port(string k){return k.Replace("usb:","USB ");}
    string wiringFile="", wiringNote="";
    bool autoLeft,autoRight;
    string[][] layouts;
    static bool ValidPair(string[] pair){
        return pair!=null && pair.Length==2 && pair[0]!=pair[1] &&
            pair.All(p=>p!=null && Regex.IsMatch(p,@"^usb:\d+-\d+(\.\d+)*$"));
    }
    void MatchLayout(){
        autoLeft=autoRight=false;
        wiringFile=wiringNote="";
        var model=Field("机器人机型");
        if(!Scanned() || result.rows.Any(i=>i.key=="model" && i.state=="warn") ||
           (model!="宇树 G1" && model!="西湖 O1"))return;
        var usb=Usb();
        if(usb.Length<1 || usb.Length>2)return;
        bool g1=model=="宇树 G1";
        wiringFile=Path.Combine(Path.GetDirectoryName(mapFile),"wrist-"+(g1?"G1":"O1")+".json");
#if LOCAL_TEST
        wiringFile=mapFile+".layouts-"+(g1?"G1":"O1");
#endif
        // The operator identified the surviving left camera. Earlier two-camera logs
        // put its partner on .1. Never infer a side from cameraN or videoN.
        layouts=g1?new[]{new[]{"usb:2-2.1.3","usb:2-2.1.1"}}:new string[0][];
        if(File.Exists(wiringFile)){
            try{
                var saved=new JavaScriptSerializer().Deserialize<string[][]>(File.ReadAllText(wiringFile));
                if(saved==null || !saved.All(ValidPair))throw new InvalidDataException();
                layouts=saved;
            }catch{wiringFile="";saveError="同型号接线规则读取失败，已保留本机设置。";return;}
        }
        if(leftPort!="" && rightPort!="")return;
        var matches=layouts.Where(p=>usb.All(u=>p.Contains(u.key)) &&
            (leftPort=="" || leftPort==p[0]) && (rightPort=="" || rightPort==p[1])).ToArray();
        if(matches.Length!=1)return;
        autoLeft=leftPort=="";
        autoRight=rightPort=="";
        leftPort=matches[0][0];rightPort=matches[0][1];
        wiringNote=model+" · 按接线推断左右腕，换线后请核对。";
    }
    void RememberLayout(){
        var pair=new[]{leftPort,rightPort};
        if(wiringFile=="" || !ValidPair(pair) || Usb().Length!=2 || Usb().Any(u=>!pair.Contains(u.key)))return;
        var updated=layouts.Where(p=>!p.All(pair.Contains)).Concat(new[]{pair}).ToArray();
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(wiringFile));
            File.WriteAllText(wiringFile,new JavaScriptSerializer().Serialize(updated));
            layouts=updated;
            wiringNote="已保存，其他同型号机器人将按这组插口推断左右腕。";
        }catch{saveError="未能保存同型号接线规则。";}
        Render();
    }
    void LoadPorts(string address){
        leftPort=rightPort=mapFile=saveError="";
        autoLeft=autoRight=false;
        wiringFile=wiringNote="";
        string sn=Field("机器人序列号");
        string headSerial=Field("头部相机序列号");
        string identifier=String.IsNullOrEmpty(sn)?"host-"+address.ToLowerInvariant():"sn-"+sn;
        if(String.IsNullOrEmpty(sn) && !String.IsNullOrEmpty(headSerial))identifier="head-"+headSerial;
        var hash=System.Security.Cryptography.SHA256.Create();
        string name=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(identifier))).Replace("-","");
        hash.Dispose();
        mapFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WLRobot","ports-"+name+".json");
#if LOCAL_TEST
        mapFile=Path.Combine(Environment.CurrentDirectory,"test-ports.json");
#endif
        try{
            if(!File.Exists(mapFile)){MatchLayout();return;}
            var saved=new JavaScriptSerializer().Deserialize<string[]>(File.ReadAllText(mapFile));
            if(saved==null || saved.Length!=2 || saved.Any(k=>k==null || (k!="" && !Regex.IsMatch(k,@"^usb:\d+-\d+(\.\d+)*$"))) ||
                saved[0]!="" && saved[0]==saved[1])throw new InvalidDataException();
            leftPort=saved[0];rightPort=saved[1];
        }catch{saveError="未能读取上次的位置设置，请重新选择。";}
        if(saveError=="")MatchLayout();
    }
    void BindPort(bool left,string key){
        if((left?rightPort:leftPort)==key && key!="")return;
        wiringNote="";
        if(autoLeft)leftPort="";
        if(autoRight)rightPort="";
        autoLeft=autoRight=false;
        if(left)leftPort=key;else rightPort=key;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(mapFile));
            File.WriteAllText(mapFile,new JavaScriptSerializer().Serialize(new[]{leftPort,rightPort}));
            saveError="";
        }catch{saveError="未能保存设置，本次选择仅在当前结果中生效。";}
        Log((left?"左手":"右手")+"摄像头  "+(key==""?"解除绑定":Port(key)));
        chosen=left?"leftCam":"rightCam";Render();
    }
    Item HandCamera(bool left){
        var res=new Item(left?"leftCam":"rightCam",left?"左腕摄像头":"右腕摄像头");
        if(result==null){res.detail=error!=""?"未读取到硬件信息":"请先查询，再选择对应的 USB 插口";return res;}
        string port=left?leftPort:rightPort;
        var camera=Usb().FirstOrDefault(i=>i.key==port);
        if(camera!=null){
            res.state=camera.state;
            res.detail=Port(port)+"  ·  "+camera.label+"  ·  "+camera.detail;
        }else if(!Scanned()){
            res.state="unknown";res.detail="未读取到 USB 设备列表";
        }else if(port!=""){
            res.state="bad";res.detail=Port(port)+" 未识别到摄像头，请检查接线或插口";
        }else{
            res.state="unknown";res.detail=Usb().Length==0?"未发现其他 USB 摄像头，请检查手部接线":"请根据实际接线选择插口";
        }
        if(left?autoLeft:autoRight)res.detail="按接线推断 · "+res.detail;
        return res;
    }
    Item[] Cameras(){
        Item head=result==null?null:result.rows.FirstOrDefault(i=>i.key=="depth");
        if(head==null){
            head=new Item("depth","头部摄像头");
            head.detail=result!=null || error!=""?"未读取到硬件信息":"自动识别设备和视频节点";
            if(result!=null)head.state="unknown";
        }
        return new[]{head,HandCamera(true),HandCamera(false)};
    }
    static string CameraTitle(Item item) {
        if(item.state=="unknown" && item.detail=="请根据实际接线选择插口")return "待绑定";
        if(item.state=="ok")return "已连接";
        if(item.state=="bad")return "未识别";
        return Title(item.state);
    }
    void CameraView(StackPanel list,Item[] cams){
        var usb=Usb();
        if(result!=null){
            int ok=cams.Count(i=>i.state=="ok");
            var hands=Hands();
            int handCount=hands.Count(i=>i.state=="ok");
            bool bad=cams.Concat(hands).Any(i=>i.state=="bad");
            var unassigned=usb.Where(i=>i.key!=leftPort && i.key!=rightPort).ToArray();
            int seen=usb.Count(i=>i.state=="ok")+(cams[0].state=="ok"?1:0);
            string captionText=(Scanned() && usb.Length<=2?"识别相机 "+seen+"/3":"相机已定位 "+ok+"/3")+"    灵巧手在线 "+handCount+"/2";
            if(leftPort!="" && rightPort!="")captionText="相机 "+ok+"/3    灵巧手 "+handCount+"/2 已连接";
            State(ok==3 && handCount==2?"ok":bad?"bad":"warn",captionText);
            Get<TextBlock>("Summary").Text=saveError!=""?saveError:!Scanned()?"无法读取完整的 USB 设备列表。":
              wiringNote!=""?wiringNote:
              unassigned.Length==1 && (leftPort=="" || rightPort=="")?
              "发现未绑定相机 "+Port(unassigned[0].key)+"，请核对它所在的手腕。":
              "除头部外识别到 "+usb.Length+" 台 USB 相机   ·   "+(leftPort=="" || rightPort==""?"新接线请核对左右腕，可保存为同型号规则。":"已记住左右腕插口，换线后请重新核对。");
        }else if(cts==null && error==""){
            Get<TextBlock>("Summary").Text="头部和腕部相机按 USB 识别，左右灵巧手按各自的驱动反馈检查。";
        }
        foreach(var cam in cams){
            var selected=chosen==cam.key;
            var card=new Border{Padding=new Thickness(17,10,17,10),BorderThickness=new Thickness(0,0,0,1),
                BorderBrush=B("#DFE8F5"),Background=selected?B("#EDF5FF"):Brushes.White};
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(42)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(115)});
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(30)});
            grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(30)});
            var icon=new System.Windows.Shapes.Path{Data=Geometry.Parse("M2,6 H6 L8,3 H15 L17,6 H21 V19 H2 Z M15.5,12 A4,4 0 1 1 7.5,12 A4,4 0 1 1 15.5,12"),
                Stroke=B("#2065D9"),StrokeThickness=1.65,StrokeLineJoin=PenLineJoin.Round,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            var tile=new Border{Background=B("#EAF2FF"),CornerRadius=new CornerRadius(8),Width=34,Height=34,Child=icon,HorizontalAlignment=HorizontalAlignment.Left};
            Grid.SetRowSpan(tile,2);grid.Children.Add(tile);
            var title=Label(cam.label,"#142F52",15);title.FontWeight=FontWeights.Bold;
            Grid.SetColumn(title,1);grid.Children.Add(title);
            string status=cts!=null?"busy":error!="" && result==null?"unknown":cam.state;
            var badge=new Border{Background=B(Tint(status)),Child=Tag(status,status==cam.state?CameraTitle(cam):Title(status)),
                Height=22,Width=72,CornerRadius=new CornerRadius(5),HorizontalAlignment=HorizontalAlignment.Left};
            Grid.SetRow(badge,1);Grid.SetColumn(badge,1);grid.Children.Add(badge);
            if(cam.key=="depth"){
                var t=Label("Intel RealSense "+(Field("头部相机型号")??"D435 / D435i")+"   ·   自动识别","#255BB3",13);t.FontWeight=FontWeights.SemiBold;
                Grid.SetColumn(t,2);grid.Children.Add(t);
            }else{
                bool isLeft=cam.key=="leftCam";
                string current=isLeft?leftPort:rightPort,other=isLeft?rightPort:leftPort;
                var box=new ComboBox{Height=28,FontSize=13,Padding=new Thickness(7,2,6,2),VerticalContentAlignment=VerticalAlignment.Center,
                    IsEnabled=result!=null && Scanned() && (usb.Length>0 || current!=""),ToolTip="按机器人自身左右方向选择。先取消已有绑定，才能将该插口改到另一只手。"};
                box.Items.Add(new ComboBoxItem{Content="选择 USB 插口",Tag=""});
                foreach(var u in usb){
                    var opt=new ComboBoxItem{Content=Port(u.key)+"   "+u.detail+"   "+u.label+(other==u.key?"  (已绑定)":""),Tag=u.key,IsEnabled=other!=u.key};
                    box.Items.Add(opt);
                    if(current==u.key)box.SelectedItem=opt;
                }
                if(current!="" && box.SelectedIndex<0){
                    box.SelectedIndex=box.Items.Add(new ComboBoxItem{Content=Port(current)+"  (本次未识别)",Tag=current});
                }
                if(box.SelectedIndex<0)box.SelectedIndex=0;
                box.SelectionChanged+=(s,e)=>{
                    var opt=box.SelectedItem as ComboBoxItem;
                    if(opt!=null && current!=(string)opt.Tag)BindPort(isLeft,(string)opt.Tag);
                };
                Grid.SetColumn(box,2);grid.Children.Add(box);
            }
            var detail=Label(cts!=null?"正在查询设备…":cam.detail,cam.state=="bad"?"#C3424C":"#5D708B",12);
            detail.ToolTip=detail.Text;
            Grid.SetRow(detail,1);Grid.SetColumn(detail,2);grid.Children.Add(detail);
            card.Child=grid;displayed[cam.key]=card;list.Children.Add(card);
        }
        var pair=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=2,Margin=new Thickness(10,12,10,7)};
        foreach(var hand in Hands()){
            var panel=new StackPanel();
            var status=cts!=null?"busy":hand.state;
            var title=new DockPanel();
            var text=status=="ok"?"已连接":status=="bad"?"已断开":status=="unknown"?"无反馈":Title(status);
            var tag=new Border{Background=B(Tint(status)),CornerRadius=new CornerRadius(5),Height=23,Width=77,Child=Tag(status,text)};
            DockPanel.SetDock(tag,Dock.Right);title.Children.Add(tag);
            var name=Label(hand.label,"#142F52",15);name.FontWeight=FontWeights.Bold;title.Children.Add(name);
            panel.Children.Add(title);
            var detail=Label(hand.detail,"#536D8C",12);
            detail.TextWrapping=TextWrapping.Wrap;detail.Margin=new Thickness(0,7,0,0);panel.Children.Add(detail);
            var box=new Border{Background=B(chosen==hand.key?"#E9F2FF":"#F9FBFF"),BorderThickness=new Thickness(1),
                BorderBrush=B(chosen==hand.key?"#4381EB":"#DFE8F5"),CornerRadius=new CornerRadius(8),
                Padding=new Thickness(12,10,12,10),Margin=new Thickness(5,0,5,0),Child=panel};
            pair.Children.Add(box);displayed[hand.key]=box;
        }
        list.Children.Add(pair);
        var caption=Label("动捕网关  "+(Field("动捕网关")??(result==null?"—":"暂无近期频率"))+"     ·     灵巧手以 65 秒内的独立反馈为准。","#60748F",12);
        var foot=new DockPanel();
        if(result!=null && wiringFile!="" && !autoLeft && !autoRight && usb.Length==2 &&
           usb.All(u=>u.key==leftPort || u.key==rightPort) && !layouts.Any(p=>p[0]==leftPort && p[1]==rightPort)){
            var reuse=new Button{Content="同型号复用",Margin=new Thickness(4,0,12,8),FontSize=12,
                ToolTip="将已核对的左右腕插口用于其他同型号、相同接线的机器人"};
            reuse.Click+=(s,e)=>RememberLayout();
            DockPanel.SetDock(reuse,Dock.Right);foot.Children.Add(reuse);
        }
        caption.Margin=new Thickness(16,3,12,10);caption.TextWrapping=TextWrapping.Wrap;foot.Children.Add(caption);list.Children.Add(foot);
    }
}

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
    static bool Inventory(Item i){return i.key=="usbscan" || i.key=="depth" || i.key.StartsWith("usb:");}
    Item[] Usb(){return result==null?new Item[0]:result.rows.Where(r=>r.key.StartsWith("usb:")).ToArray();}
    bool Scanned(){return result!=null && result.rows.Any(i=>i.key=="usbscan" && i.state=="ok");}
    static string Port(string k){return k.Replace("usb:","USB ");}
    void LoadPorts(string address){
        leftPort=rightPort=mapFile=saveError="";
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
            if(!File.Exists(mapFile))return;
            var saved=new JavaScriptSerializer().Deserialize<string[]>(File.ReadAllText(mapFile));
            if(saved==null || saved.Length!=2 || saved.Any(k=>k==null || (k!="" && !Regex.IsMatch(k,@"^usb:\d+-\d+(\.\d+)*$"))) ||
                saved[0]!="" && saved[0]==saved[1])throw new InvalidDataException();
            leftPort=saved[0];rightPort=saved[1];
        }catch{saveError="未能读取上次的位置设置，请重新选择。";}
    }
    void BindPort(bool left,string key){
        if((left?rightPort:leftPort)==key && key!="")return;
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
        var res=new Item(left?"leftCam":"rightCam",left?"左手摄像头":"右手摄像头");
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
            string top=ok+" / 3 台已连接";
            bool bad=cams.Any(i=>i.state=="bad");
            State(ok==3?"ok":bad?"bad":"warn","摄像头  "+top);
            Get<TextBlock>("Summary").Text=saveError!=""?saveError:!Scanned()?"无法读取完整的 USB 设备列表。":
              "识别到 "+usb.Length+" 台其他摄像头   ·   "+(leftPort=="" || rightPort==""?"请核对左右手插口，选择后自动保存。":"已记住左右手插口，换线后请重新核对。");
        }else if(cts==null && error==""){
            Get<TextBlock>("Summary").Text="自动识别 D435 / D435i。请核对左右手的 USB 插口。";
        }
        foreach(var cam in cams){
            var selected=chosen==cam.key;
            var card=new Border{Padding=new Thickness(18,18,18,18),BorderThickness=new Thickness(0,0,0,1),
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
    }
}

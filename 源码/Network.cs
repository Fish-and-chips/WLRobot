using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Controls;

partial class PanelApp {
    string savedSuit="";
    bool manualSuit, fillingSuit, suitEdited;
    static readonly Regex HeartLine=new Regex(
        @"^\[(?<time>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3})\] \[libwr\.json-inputport\] \[\w+\] \[(?<pc>[\d.]+)<-(?<hub>[\d.]+)\]\s*(?<body>\{.*\})\s*$");

    static string FindHub(TextReader input,DateTime now){
        var json=new JavaScriptSerializer();
        string found="",line;
        while((line=input.ReadLine())!=null){
            if(!line.Contains("\"heart\"") || line.Length>8192)continue;
            var match=HeartLine.Match(line);
            DateTime time;
            if(!match.Success || !DateTime.TryParseExact(match.Groups["time"].Value,
                "yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture,DateTimeStyles.None,out time)
                || time>now || (now-time).TotalSeconds>30)continue;
            string ip=match.Groups["hub"].Value;
            if(!IsAddress(ip) || ip==match.Groups["pc"].Value)continue;
            Dictionary<string,object> msg;
            try{msg=json.Deserialize<Dictionary<string,object>>(match.Groups["body"].Value);}
            catch(ArgumentException){continue;}
            catch(InvalidOperationException){continue;}
            object role,cmd;
            if(msg==null || !msg.TryGetValue("sendRole",out role) || !Equals(role,"hub")
                || !msg.TryGetValue("cmdName",out cmd) || !Equals(cmd,"heart"))continue;
            if(found!="" && found!=ip)return ""; // Multiple active receivers need a manual choice.
            found=ip;
        }
        return found;
    }
    static string DetectSuit(){
#if !LOCAL_TEST && !PREVIEW
        try{
            var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Noitom","libwr");
            // Axis Studio timestamps filenames at launch. LastWriteTime can lag while the log is open.
            var path=Directory.EnumerateFiles(dir,"libwr-*.log").OrderByDescending(p=>p,StringComparer.Ordinal).FirstOrDefault();
            if(path==null)return "";
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                file.Position=Math.Max(0L,file.Length-131072);
                using(var reader=new StreamReader(file))return FindHub(reader,DateTime.Now);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
#endif
        return "";
    }
    void FillSuit(string detected){
        if(manualSuit)return;
        var box=Get<TextBox>("SuitIP");
        fillingSuit=true;
        try{box.Text=detected!=""?detected:savedSuit;}
        finally{fillingSuit=false;}
        box.ToolTip=(detected!=""?"已从 Axis Studio 接收器心跳自动识别。":
            savedSuit!=""?"未识别到唯一接收器，使用已保存的地址。":"未识别到唯一接收器，可手动输入。")+
            "手动填写优先，清空后点击查询可恢复自动识别。";
    }
    void SuitEdited(){
        if(fillingSuit)return;
        var box=Get<TextBox>("SuitIP");
        suitEdited=true;
        manualSuit=box.Text.Trim()!="";
        if(!manualSuit)savedSuit="";
        box.ToolTip="手动填写优先，清空后点击查询可恢复自动识别。";
        Reset();
    }
    string ResolveSuit(){
        if(!manualSuit)FillSuit(DetectSuit());
        string ip=Get<TextBox>("SuitIP").Text.Trim();
        if(suitEdited){
            SaveStation(manualSuit?ip:"");
            suitEdited=false;
        }
        return ip;
    }
    static string StationFile(){
        return Path.Combine(Path.GetDirectoryName(ProfileFile()),"mocap-ip.txt");
    }
    void LoadStation(){
#if !LOCAL_TEST && !PREVIEW
        try{savedSuit=File.ReadAllText(StationFile()).Trim();}catch(IOException){}catch(UnauthorizedAccessException){}
#endif
        FillSuit(DetectSuit());
    }
    void SaveStation(string ip){
#if !LOCAL_TEST && !PREVIEW
        if(ip!="" && !IsAddress(ip))return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(StationFile()));
            File.WriteAllText(StationFile(),ip);
        }catch(Exception){Log("动捕服地址无法保存，当前查询不受影响。");}
#endif
    }
    static bool IsAddress(string s){
        IPAddress parsed;
        if(!IPAddress.TryParse(s,out parsed) || parsed.AddressFamily!=AddressFamily.InterNetwork || parsed.ToString()!=s)return false;
        int first=parsed.GetAddressBytes()[0];
        return first>0 && first<224 && !IPAddress.IsLoopback(parsed);
    }
    static string RouteTo(string ip){
        if(!IsAddress(ip))return "";
        try{
            using(var udp=new UdpClient(AddressFamily.InterNetwork)){
                // Select the Windows route without sending a datagram.
                udp.Connect(IPAddress.Parse(ip),22);
                return ((IPEndPoint)udp.Client.LocalEndPoint).Address.ToString();
            }
        }catch(SocketException){return "";}
    }
    static async Task<string> TestSuit(string ip){
        if(ip=="")return "未设置";
        if(!IsAddress(ip))return "格式有误";
        try{
            using(var ping=new Ping()){
                var reply=await ping.SendPingAsync(IPAddress.Parse(ip),900).ConfigureAwait(false);
                return reply.Status==IPStatus.Success?"有应答":"无应答";
            }
        }catch(Exception){return "未测到";}
    }
    void ShowSuit(string text){
        var status=Get<TextBlock>("SuitState");
        status.Text=text;
        status.Foreground=B(text=="有应答"?Hue("ok"):text=="格式有误" || text=="无应答"?Hue("warn"):"#5E7291");
        status.ToolTip="仅表示该 IP 的网络应答，超时不能证明动捕服掉线。动捕网关的接收频率单独显示。";
    }
    void ShowAddresses(){
        var device=Get<TextBox>("Host").Text.Trim().Split(':')[0];
        var suit=Get<TextBox>("SuitIP").Text.Trim();
        var ssh=Field("SSH 机器人 IP");
        string robot=IsAddress(ssh)?ssh:device;
        string local=RouteTo(robot);
        var pc=new List<string>();
        var robotIPs=new List<string>();
        if(IsAddress(local))pc.Add(local);
        if(IsAddress(robot))robotIPs.Add(robot);
        var physical=(Field("机器人网卡 IP")??"").Split('、').Where(IsAddress).ToArray();
        robotIPs.AddRange(physical);
        string suitRoute=RouteTo(suit);
        if(IsAddress(suitRoute))pc.Add(suitRoute);
#if !PREVIEW
        if(pc.Count==0){
            try{
                pc.AddRange(NetworkInterface.GetAllNetworkInterfaces()
                  .Where(n=>n.OperationalStatus==OperationalStatus.Up && n.NetworkInterfaceType==NetworkInterfaceType.Ethernet
                    && n.GetPhysicalAddress().GetAddressBytes().Length>0 && !n.Description.ToLowerInvariant().Contains("virtual"))
                  .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Select(a=>a.Address.ToString()).Where(IsAddress));
            }catch(NetworkInformationException){}
        }
#endif
        var pcBox=Get<TextBlock>("LocalIP");var robotBox=Get<TextBlock>("RobotIP");
        pcBox.Text=pc.Count>0?String.Join("  /  ",pc.Distinct()):"查询后显示";
        pcBox.ToolTip="到机器人："+(local==""?"未确定":local)+"\n到动捕服："+(suitRoute==""?"未确定":suitRoute);
        robotBox.Text=robotIPs.Count>0?String.Join("  /  ",robotIPs.Distinct()):"查询后显示";
        robotBox.ToolTip=result==null?"当前为输入的目标，尚未验证连接":"SSH 连接地址及机器人实际网卡地址";
        Get<TextBlock>("RobotLabel").Text=Field("机器人机型")??"机体示意";
        if(result==null)ShowSuit(suit==""?"未设置":IsAddress(suit)?"待查询":"格式有误");
    }
    string AddressReport(){
        return "本机 IP  "+Get<TextBlock>("LocalIP").Text+"\n机器人 IP  "+Get<TextBlock>("RobotIP").Text+
            "\n动捕服 IP  "+Get<TextBox>("SuitIP").Text.Trim()+"   "+Get<TextBlock>("SuitState").Text+
            "\n动捕网关  "+(Field("动捕网关")??"未读取到近期频率");
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Xml;

internal static class Updates {
    public const string Repo="Fish-and-chips/WLRobot-releases";
    public const string Latest="https://github.com/"+Repo+"/releases/latest";
    public static readonly Version Current=Version.Parse(Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
    public class Asset {
        public string name {get;set;}
        public string digest {get;set;}
        public long size {get;set;}
    }
    public class Release {
        public string tag_name {get;set;}
        public string body {get;set;}
        public bool draft {get;set;}
        public bool prerelease {get;set;}
        public Asset[] assets {get;set;}
        public Version Version {get;set;}
        public string Hash {get;set;}
        public long Size {get;set;}
    }

    static byte[] Get(string url,int cap,bool asset) {
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var uri=new Uri(url);
        for(int redirects=0;redirects<5;redirects++){
            if(uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo!="" ||
              !(asset?new[]{"github.com","release-assets.githubusercontent.com","objects.githubusercontent.com"}.Contains(uri.Host):uri.Host=="api.github.com" || uri.Host=="github.com"))
                throw new InvalidDataException("下载来源未通过校验。");
            var request=(HttpWebRequest)WebRequest.Create(uri);
            request.AllowAutoRedirect=false;request.UserAgent="WLRobot/"+Current;
            request.Timeout=15000;request.ReadWriteTimeout=15000;
            request.Accept=asset?"application/octet-stream":"application/vnd.github+json";
            request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using(var resp=(HttpWebResponse)request.GetResponse()){
                if(asset && (int)resp.StatusCode>=300 && (int)resp.StatusCode<400 && resp.Headers["Location"]!=null){
                    uri=new Uri(uri,resp.Headers["Location"]);continue;
                }
                if(resp.StatusCode!=HttpStatusCode.OK || resp.ContentLength>cap)
                    throw new InvalidDataException("GitHub 返回内容异常。");
                using(var stream=resp.GetResponseStream())
                using(var buffer=new MemoryStream()){
                    byte[] chunk=new byte[16384];int count;
                    while((count=stream.Read(chunk,0,chunk.Length))>0){
                        if(buffer.Length+count>cap)throw new InvalidDataException("下载超过大小限制。");
                        buffer.Write(chunk,0,count);
                    }
                    return buffer.ToArray();
                }
            }
        }
        throw new InvalidDataException("下载重定向次数过多。");
    }
    internal static Release Parse(string json){
        var release=new JavaScriptSerializer().Deserialize<Release>(json);
        Version version;
        if(release==null || release.draft || release.prerelease ||
           !Regex.IsMatch(release.tag_name??"",@"\Av\d{1,5}\.\d{1,5}\.\d{1,5}\z") ||
           !Version.TryParse(release.tag_name.Substring(1),out version))
            throw new InvalidDataException("未找到可用的正式版本。");
        release.Version=version;
        release.body=Regex.Replace(release.body??"",Metadata,"").Trim();
        if(version<=Current)return release;
        var exe=(release.assets??new Asset[0]).SingleOrDefault(a=>a.name=="WLRobot.exe");
        if(exe==null || exe.size<=0 || exe.size>32*1024*1024)
            throw new InvalidDataException("新版缺少有效的 WLRobot.exe。");
        var digest=exe.digest??"";
        if(!Regex.IsMatch(digest,@"\Asha256:[a-fA-F0-9]{64}\z"))
            throw new InvalidDataException("缺少 GitHub 的 SHA-256 校验值，已停止更新。");
        release.Hash=digest.Substring(7);release.Size=exe.size;
        return release;
    }
    const string Metadata=@"(?m)^SHA256: ([a-fA-F0-9]{64}) \(([0-9]{1,9}) bytes\)[ \t\r]*$";
    internal static Release FromFeed(string xml){
        var doc=new XmlDocument{XmlResolver=null};
        var opts=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1048576};
        using(var reader=XmlReader.Create(new StringReader(xml),opts))doc.Load(reader);
        var ns=new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("a","http://www.w3.org/2005/Atom");
        const string prefix="https://github.com/"+Repo+"/releases/tag/";
        foreach(XmlNode entry in doc.SelectNodes("/a:feed/a:entry",ns)){
            var link=entry.SelectSingleNode("a:link[@rel='alternate']/@href",ns);
            var content=entry.SelectSingleNode("a:content",ns);
            if(link==null || content==null || !link.Value.StartsWith(prefix,StringComparison.Ordinal))continue;
            var tag=link.Value.Substring(prefix.Length);
            if(!Regex.IsMatch(tag,@"\Av\d{1,5}\.\d{1,5}\.\d{1,5}\z"))continue;
            var body=WebUtility.HtmlDecode(Regex.Replace(content.InnerText,"<[^>]*>","\n")).Trim();
            var matches=Regex.Matches(body,Metadata);
            if(matches.Count!=1)throw new InvalidDataException("正式版发布说明缺少有效校验值。");
            var match=matches[0];
            var asset=new Asset{name="WLRobot.exe",size=long.Parse(match.Groups[2].Value),digest="sha256:"+match.Groups[1].Value};
            return Parse(new JavaScriptSerializer().Serialize(new {tag_name=tag,body=body,assets=new[]{asset}}));
        }
        throw new InvalidDataException("未找到正式发布记录。");
    }
    internal static Release Check(){
        try{return Parse(Encoding.UTF8.GetString(Get("https://api.github.com/repos/"+Repo+"/releases/latest",1048576,false)));}
        catch(WebException ex){
            if(ex.Response!=null)ex.Response.Dispose();
            return FromFeed(Encoding.UTF8.GetString(Get("https://github.com/"+Repo+"/releases.atom",1048576,false)));
        }
    }
    internal static string Digest(byte[] bytes){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
    }
    internal static void Verify(Release r,byte[] bytes){
        if(r.Version<=Current || bytes.LongLength!=r.Size || !String.Equals(Digest(bytes),r.Hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("文件长度、版本或 SHA-256 校验失败，已取消安装。");
    }
    internal static void Install(Release release){
        string target=Assembly.GetExecutingAssembly().Location;
        if(!new[]{"WLRobot.exe","机器人一键检查.exe"}.Contains(Path.GetFileName(target),StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("请先将程序文件名恢复为机器人一键检查.exe 或 WLRobot.exe，再检查更新。");
        string folder=Path.GetDirectoryName(target);
        string temp=Path.Combine(folder,".wlrobot-"+Guid.NewGuid().ToString("N")+".tmp");
        string backup=target+".v"+Current+"."+DateTime.Now.ToString("yyyyMMddHHmmss")+".bak";
        string url="https://github.com/"+Repo+"/releases/download/"+release.tag_name+"/WLRobot.exe";
        var bytes=Get(url,(int)release.Size,true);
        Verify(release,bytes);
        using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            file.Write(bytes,0,bytes.Length);
        }
        try{
            Verify(release,File.ReadAllBytes(temp));
            var v=FileVersionInfo.GetVersionInfo(temp);
            if(v.ProductName!="WLRobot" || new Version(v.FileMajorPart,v.FileMinorPart,v.FileBuildPart)!=release.Version)
                throw new InvalidDataException("程序名称或文件版本与发布信息不符。");
            File.Move(target,backup);
            bool moved=false;
            try {
                File.Move(temp,target);moved=true;
                using(var guard=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    Verify(release,File.ReadAllBytes(target));
                    var child=Process.Start(new ProcessStartInfo(target){WorkingDirectory=folder,UseShellExecute=false});
                    if(child==null || child.WaitForExit(900))throw new IOException("新版未能启动。");
                    child.Dispose();
                }
            }catch{
                if(moved)File.Move(target,temp);
                File.Move(backup,target);
                throw;
            }
        }finally{
            try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}
        }
    }
}

partial class PanelApp {
    bool updating;
    static string ProfileFile(){
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WLRobot","connection.json");
    }
    void LoadProfile(){
#if !LOCAL_TEST && !PREVIEW
        try{
            var data=new JavaScriptSerializer().Deserialize<string[]>(File.ReadAllText(ProfileFile()));
            if(data!=null && data.Length==2){
                Get<TextBox>("Host").Text=data[0];Get<TextBox>("User").Text=data[1];
            }
        }catch(Exception){}
#endif
    }
    void SaveProfile(string address,string user){
#if !LOCAL_TEST && !PREVIEW
        try{
            string file=ProfileFile();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file,new JavaScriptSerializer().Serialize(new[]{address,user}));
        }catch(Exception){Log("无法保存本机地址和用户名。");}
#endif
    }
    void SetupUpdates(){
        var revision=Assembly.GetExecutingAssembly().GetName().Version.Revision;
        Get<TextBlock>("AppVersion").Text="v"+Updates.Current+(revision>0?" 本地版":"");
        Get<Button>("CheckUpdate").Click+=(s,e)=>CheckUpdate();
        win.Closing+=(s,e)=>{if(updating)e.Cancel=true;};
    }
    async void CheckUpdate(){
        if(updating || cts!=null)return;
        var button=Get<Button>("CheckUpdate");
        var query=Get<Button>("Query");
        button.IsEnabled=query.IsEnabled=false;button.Content="检查中…";
        bool restart=false;
        try{
            var r=await Task.Run(()=>Updates.Check());
            if(!win.IsVisible)return;
            if(r.Version<=Updates.Current){
                MessageBox.Show(win,"当前版本 v"+Updates.Current+" 已是最新正式版。","检查更新",MessageBoxButton.OK,MessageBoxImage.Information);
                return;
            }
            string notes=(r.body??"").Trim();
            if(notes.Length>650)notes=notes.Substring(0,650)+"…";
            string message="当前版本    v"+Updates.Current+"\n最新版本    "+r.tag_name+"\n\n"+notes+
                "\n\n更新将重启程序并保留本机设置。是否立即下载并更新？";
            if(MessageBox.Show(win,message,"发现新版本",MessageBoxButton.YesNo,MessageBoxImage.Question,
                MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            updating=true;button.Content="正在更新…";
            await Task.Run(()=>Updates.Install(r));
            restart=true;
        }catch(Exception ex){
            if(!win.IsVisible)return;
            string reason=ex is WebException?"无法连接 GitHub 或访问发布文件，请检查网络后重试。":ex.Message;
            if(MessageBox.Show(win,reason+"\n\n是否前往 GitHub 下载页？","更新未完成",MessageBoxButton.YesNo,
                MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes){
                try{Process.Start(new ProcessStartInfo(Updates.Latest){UseShellExecute=true});}
                catch{MessageBox.Show(win,Updates.Latest,"下载地址");}
            }
        }finally{
            updating=false;button.Content="检查更新";button.IsEnabled=query.IsEnabled=true;
            if(restart)win.Close();
        }
    }
}

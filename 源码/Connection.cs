using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;

public class Item {
    public string key, label, state, detail;
    public Item() {}
    public Item(string k, string name) { key=k; label=name; detail="—"; state="idle"; }
}
public class Report {
    public Item[] rows, info;
}
public static class Connection {
    static readonly Encoding Utf8 = new UTF8Encoding(false);
    public static string Resource(string name) {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var sr=new StreamReader(stream,Utf8)) return sr.ReadToEnd();
    }

    // ssh.exe starts this same GUI executable as its SSH_ASKPASS helper.
    // No password is placed in process arguments, the probe, or files.
    public static int Answer(string[] args) {
        string prompt=String.Join(" ",args);
        string value=Environment.GetEnvironmentVariable("WLR_ASK");
        if(String.IsNullOrEmpty(value)) return 1;
        if(prompt.Contains("authenticity of host") && prompt.Contains("fingerprint")) {
            var res=MessageBox.Show("首次连接，请与机器人管理员核对主机指纹。\n确认一致并记住此主机吗？\n\n"+prompt,
                "机器人一键检查 · 核对 SSH 主机", MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
            Console.WriteLine(res==MessageBoxResult.Yes ? "yes":"no");
            return 0;
        }
        if(!prompt.TrimEnd().EndsWith("password:",StringComparison.OrdinalIgnoreCase) || value=="key") return 1;
        byte[] raw=ProtectedData.Unprotect(Convert.FromBase64String(value),null,DataProtectionScope.CurrentUser);
        using(Stream output=Console.OpenStandardOutput()){
            output.Write(raw,0,raw.Length);
            output.WriteByte(10);
        }
        Array.Clear(raw,0,raw.Length);
        return 0;
    }
    public static string Explain(string err) {
        var s=err.ToLowerInvariant();
        if(s.Contains("identification has changed")) return "主机指纹已变更，请核实机器人身份和地址。";
        if(s.Contains("host key verification") || s.Contains("no ed25519 host key")) return "未通过主机指纹验证，请先核对 SSH 主机身份。";
        if(s.Contains("permission denied") || s.Contains("authentication failed")) return "登录失败，请检查 SSH 用户名、密码或密钥。";
        if(s.Contains("timed out") || s.Contains("unreachable") || s.Contains("no route")) return "连接超时，请检查机器人电源、网络和 IP 地址。";
        if(s.Contains("refused")) return "连接被拒绝，请检查 SSH 服务和端口。";
        if(s.Contains("resolve hostname")) return "无法解析主机名，请检查机器人地址。";
        if(s.Contains("python3")) return "机器人端 Python 3 运行失败，请查看查询日志。";
        return "未能完成 SSH 查询，请查看查询日志。";
    }
    public static Report Parse(string data) {
        var line=data.Split('\n').LastOrDefault(x=>x.StartsWith("WLR_RESULT="));
        if(line==null) throw new Exception("未收到机器人状态，请确认远端能运行 Python 3。");
        var report=new JavaScriptSerializer().Deserialize<Report>(line.Substring(11));
        if(report==null || report.rows==null || report.info==null || report.rows.Length==0 ||
           report.rows.Length>80 || report.info.Length>80 || report.rows.Any(i=>i==null || i.key==null || i.label==null ||
           !new[]{"ok","bad","warn","unknown"}.Contains(i.state)) || report.info.Any(i=>i==null))
            throw new Exception("返回的设备状态格式不完整。");
        return report;
    }
    public static Report Query(string target,string user,string password,CancellationToken token,Action<string> log,string model="auto") {
        if(model!="auto" && model!="G1" && model!="O1")throw new ArgumentException("请选择 G1、O1 或自动识别。");
        var match=Regex.Match(target,@"^([a-zA-Z0-9][a-zA-Z0-9._-]{0,252})(?::([0-9]{1,5}))?$");
        int port=match.Groups[2].Success?int.Parse(match.Groups[2].Value):22;
        if(!match.Success || port>65535 || port<1) throw new Exception("请输入 IP 或主机名，可附加端口号。");
        if(!Regex.IsMatch(user,@"^[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,63}$")) throw new Exception("请填写有效的 SSH 用户名。");
        string ssh=Path.Combine(Environment.SystemDirectory,"OpenSSH","ssh.exe");
        if(!File.Exists(ssh)) throw new Exception("缺少 SSH 客户端，请在 Windows 可选功能中安装 OpenSSH 客户端。");
        string opts="-T -F NUL -o ConnectTimeout=6 -o ConnectionAttempts=1 -o NumberOfPasswordPrompts=1 "+
            "-o StrictHostKeyChecking=ask -o UpdateHostKeys=no -o ClearAllForwardings=yes "+
            (password.Length==0?"-o PreferredAuthentications=publickey ":"-o PreferredAuthentications=password ")+
            "-p "+port+" -l "+user+" "+match.Groups[1].Value+" \"python3 -B -"+(model=="auto"?"":" "+model)+"\"";
#if LOCAL_TEST
        opts="-o UserKnownHostsFile=fixture_hosts "+opts;
#endif
        var si=new ProcessStartInfo(ssh,opts) {
            UseShellExecute=false, CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardError=true,RedirectStandardOutput=true,StandardOutputEncoding=Utf8,StandardErrorEncoding=Utf8
        };
        string executable=Assembly.GetExecutingAssembly().Location;
#if LOCAL_TEST
        executable=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(executable),@"..\机器人一键检查.exe"));
#endif
        si.EnvironmentVariables["SSH_ASKPASS_REQUIRE"]="force";
        si.EnvironmentVariables["DISPLAY"]=":0";
        si.EnvironmentVariables["WLR_ASK"]=password.Length==0?"key":Convert.ToBase64String(
            ProtectedData.Protect(Utf8.GetBytes(password),null,DataProtectionScope.CurrentUser));
        log("SSH  "+target+"   /   "+(password.Length==0?"密钥登录":"密码登录"));
        si.WorkingDirectory=Path.GetDirectoryName(executable);
        si.EnvironmentVariables["SSH_ASKPASS"]=@".\"+Path.GetFileName(executable);
        if(Path.GetFileName(executable).All(c=>c<128))return RunSsh(si,token,log);

        // Windows OpenSSH can misread a Unicode SSH_ASKPASS filename. Only the
        // program is copied; the password stays in the protected process environment.
        var work=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                              "WLRobot","ssh-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string helper=Path.Combine(work,"WLRobot.exe");
        try {
            File.Copy(executable,helper);
#if LOCAL_TEST
            File.Copy("fixture_hosts",Path.Combine(work,"fixture_hosts"));
#endif
            si.WorkingDirectory=work;
            si.EnvironmentVariables["SSH_ASKPASS"]=@".\WLRobot.exe";
            return RunSsh(si,token,log);
        } finally {
            try {
#if LOCAL_TEST
                File.Delete(Path.Combine(work,"fixture_hosts"));
#endif
                File.Delete(helper);
                Directory.Delete(work);
            } catch(IOException){} catch(UnauthorizedAccessException){}
        }
    }
    static Report RunSsh(ProcessStartInfo si,CancellationToken token,Action<string> log) {
        using(var p=Process.Start(si))
        using(token.Register(()=>{try{if(!p.HasExited)p.Kill();}catch{}})) {
            try {
                var stdout=p.StandardOutput.ReadToEndAsync();
                var stderr=p.StandardError.ReadToEndAsync();
                byte[] script=Utf8.GetBytes(Resource("probe.py").Replace("\r\n","\n")+"\n");
                var write=Task.Run(()=> {
                    try{
                        using(var stream=p.StandardInput.BaseStream) stream.Write(script,0,script.Length);
                    } catch(IOException){} catch(ObjectDisposedException){}
                });
                if(!p.WaitForExit(30000)) throw new Exception("查询超过 30 秒，请检查网络或主机确认窗口。");
                token.ThrowIfCancellationRequested();
                if(!Task.WaitAll(new Task[]{stdout,stderr,write},2500)) throw new Exception("读取 SSH 输出超时。");
                string err=stderr.Result.Trim();
                if(err.Length>0) log(err.Substring(0,Math.Min(err.Length,2000)));
                if(p.ExitCode!=0) throw new Exception(Explain(err));
                return Parse(stdout.Result);
            } finally {if(!p.HasExited)p.Kill();}
        }
    }
}

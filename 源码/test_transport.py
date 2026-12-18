import os,sys,socket,subprocess,threading,time,json
from pathlib import Path
sys.path.insert(0,os.environ["TEMP"]+r"\wlrobot-ssh-testing")
import paramiko
class Server(paramiko.ServerInterface):
    def check_auth_password(self,username,password):
        print('got password request',len(password),flush=True)
        return paramiko.AUTH_SUCCESSFUL if username=='robot' and password=='Test-WLR-823' else paramiko.AUTH_FAILED
    def get_allowed_auths(self,username):return "password"
    def check_channel_request(self,kind,chanid):return paramiko.OPEN_SUCCEEDED
    def check_channel_exec_request(self,channel,command):
        return command==b'python3 -B -'
key=paramiko.RSAKey.generate(2048)
Path("fixture_hosts").write_text("[127.0.0.1]:22472 ssh-rsa "+key.get_base64()+"\n")
s=socket.socket()
s.bind(("127.0.0.1",22472))
s.listen(1)
def serve():
    sock,_=s.accept()
    t=paramiko.Transport(sock)
    t.add_server_key(key)
    t.start_server(server=Server())
    c=t.accept(15)
    if c:
        data=c.makefile('rb').read()
        assert data.decode().strip().replace('\r','')==Path('probe.py').read_text(encoding='utf8').strip()
        rows=[dict(key=k,label=label,state='ok',detail=value) for k,label,value in [
             ('host','test','TestOK'),('depth','头部摄像头','video0、video2、video4'),
             ('usbscan','USB','2'),('usb:1-3.4','USB Camera','video6'),('usb:1-3.3','USB Camera','video8')]]
        rows.extend([dict(key='leftHand',label='左灵巧手',state='bad',detail='驱动报告断开'),
                     dict(key='rightHand',label='右灵巧手',state='ok',detail='ttyACM0')])
        info=[dict(label='机器人机型',detail='宇树 G1'),dict(label='机器人网卡 IP',detail='192.0.2.2、198.51.100.2')]
        c.sendall(('WLR_RESULT='+json.dumps(dict(rows=rows,info=info))+'\n').encode())
        c.send_exit_status(0)
        c.close()
    t.close()
threading.Thread(target=serve,daemon=True).start()
try:
    sys.exit(subprocess.run([".\\Test.exe"],timeout=35).returncode)
finally:
    Path('fixture_hosts').unlink(missing_ok=True)
    Path('test-ports.json').unlink(missing_ok=True)

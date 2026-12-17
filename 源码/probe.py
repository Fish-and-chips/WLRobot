"""Read-only WLRobot inventory, sent to python3 -B over SSH."""
import datetime
import json
import os
import re
import shutil
import socket
import subprocess
from pathlib import Path

SYS = Path('/sys')
DEV = Path('/dev')
HOME = Path.home() / 'WLR_GAE'
rows, info = [], []


def read(path, size=4096):
    try:
        with open(path, 'rb') as f:
            return f.read(size).decode('utf-8', 'replace').strip('\0\r\n\t ')
    except OSError:
        return ''


def run(*args):
    try:
        p = subprocess.run(args, capture_output=True, timeout=2, stdin=subprocess.DEVNULL)
        return p.stdout.decode('utf8', 'replace').strip()[:2048] if p.returncode == 0 else ''
    except (OSError, subprocess.TimeoutExpired):
        return ''


def row(key, label, state, message):
    rows.append(dict(key=key, label=label, state=state, detail=message))


def field(label, value):
    if value:
        info.append(dict(label=label, detail=str(value)))


def host():
    name = socket.gethostname()
    model = read('/proc/device-tree/model')
    row('host', '主控电脑', 'ok', name + '  ·  SSH 已连接')
    field('主机名称', name)
    field('计算平台', model)
    sn = run('o1', '-getinfo', '-sn')
    match = re.search(r'(?<![A-Za-z0-9])([A-Z0-9]{9,24})(?![A-Za-z0-9])', sn)
    if match and any(c.isdigit() for c in match[1]) and any(c.isalpha() for c in match[1]):
        field('机器人序列号', match[1])
    osname = re.search(r'^PRETTY_NAME="?([^"\n]+)', read('/etc/os-release'), re.M)
    field('操作系统', osname[1] if osname else os.uname().sysname)
    field('内核版本', os.uname().release + '  ·  ' + os.uname().machine)
    field('处理器', '%d 核' % (os.cpu_count() or 1))
    mem = dict(re.findall(r'^(MemTotal|MemAvailable):\s*(\d+)', read('/proc/meminfo'), re.M))
    if len(mem) == 2:
        field('系统内存', '可用 %.1f / %.1f GiB' % (int(mem['MemAvailable'])/1048576, int(mem['MemTotal'])/1048576))
    disk = shutil.disk_usage('/')
    field('根分区', '可用 %.1f / %.1f GiB' % (disk.free/2**30, disk.total/2**30))
    for zone in sorted((SYS/'class/thermal').glob('thermal_zone*')):
        kind, raw = read(zone/'type'), read(zone/'temp')
        if re.match('^(cpu|gpu)(-|$)', kind, re.I) and raw.isdigit():
            field(kind[:3].upper() + ' 温度', '%.1f °C' % (int(raw)/1000))
    field('机器人时间', datetime.datetime.now().strftime('%Y-%m-%d %H:%M:%S'))


def cameras():
    usb = SYS/'bus/usb/devices'
    devices = sorted(d for d in usb.glob('*') if read(d/'idVendor') and read(d/'idProduct'))
    physical = {d.resolve() for d in devices}
    nodes = list((SYS/'class/video4linux').glob('video*'))
    # Only the closest USB device owns the video node, never an upstream hub.
    owners = {node:next((p for p in node.resolve().parents if p in physical),None) for node in nodes}
    heads, candidates = [], []
    for d in devices:
        uid = (read(d/'idVendor')+':'+read(d/'idProduct')).lower()
        product = read(d/'product')[:60]
        parent = d.resolve()
        if read(d/'bDeviceClass').lower()=='09':
            continue
        streams = [node for node in nodes if parent==owners[node]]
        head = uid in ('8086:0b07','8086:0b3a')
        if not (head or streams or uid == '0bda:5883' or re.search('camera|webcam|摄像头',product,re.I)
                or any(read(iface/'bInterfaceClass').lower()=='0e' for iface in usb.glob(d.name+':*'))):
            continue
        # Keep one record per physical USB port, even for identical VID/PID and serials.
        video = []
        for node in streams:
            index = read(node/'index')
            if (DEV/node.name).exists() and index.isdigit() and int(index)%2==0:
                video.append(node.name)
        video.sort(key=lambda name:int(name[5:]))
        state = 'ok' if len(video)>=(3 if head else 1) else 'warn'
        msg = '、'.join(video) or 'USB 已识别，无取图节点'
        if head and video and state=='warn':
            msg += '（通道不全）'
        port = 'USB '+d.name
        if head:
            model = 'D435i' if uid=='8086:0b3a' else 'D435'
            heads.append((state,port+'  ·  '+msg,model,read(d/'serial')))
        else:
            candidates.append(('usb:'+d.name,product or uid,state,msg))
        speed = read(d/'speed')
        field(port, '  ·  '.join(filter(None,[product,uid,read(d/'serial'),speed+' Mb/s' if speed else '',msg])))
    if len(heads)==1:
        row('depth','头部摄像头',*heads[0][:2])
        field('头部相机型号',heads[0][2])
        field('头部相机序列号',heads[0][3])
    elif heads:
        row('depth','头部摄像头','unknown','存在多台 D435，请核对头部设备')
    else:
        row('depth','头部摄像头','bad' if devices else 'unknown','未识别 D435 / D435i' if devices else 'USB 列表不可读')
    row('usbscan','摄像头枚举','ok' if devices else 'unknown','检测到 %d 台其他 USB 摄像头' % len(candidates) if devices else '无法读取 USB 列表')
    for camera in candidates:
        row(*camera)


def gateway_lines():
    path = HOME/'WLR_Node_Gate/log/WLR_Node_Gate.log'
    try:
        with path.open('rb') as f:
            f.seek(max(0, os.fstat(f.fileno()).st_size - 262144))
            log = f.read().decode('utf8','replace')
    except OSError:
        return None
    return log.splitlines()


def timestamp(line):
    stamp = re.search(r'(\d{4}[-/]\d\d[-/]\d\d)[ T](\d\d:\d\d:\d\d)', line)
    if stamp:
        try:
            return datetime.datetime.strptime(stamp[1].replace('/','-')+' '+stamp[2], '%Y-%m-%d %H:%M:%S')
        except ValueError:
            pass
    return None


def battery():
    now = datetime.datetime.now()
    lines = gateway_lines()
    if lines is None:
        row('battery','电池 BMS','unknown','无法读取网关日志，未获取到电量')
        return
    for line in reversed(lines):
        if not re.search(r'bms|battery|电池', line, re.I):
            continue
        soc = re.search(r'(?:\bsoc|battery[_ ]?(?:soc|level|percent|power)|电量|剩余电量|percent(?:age)?)[\s"=:：\[\]]+(\d+(?:\.\d+)?)', line, re.I)
        if not soc:
            soc = re.search(r'(\d+(?:\.\d+)?)\s*%', line)
        if not soc or not 0 <= float(soc[1]) <= 100:
            continue
        when = timestamp(line)
        parts = [soc[1]+'%']
        for pattern, unit in [('voltage|volt|电压','V'),('current|curr|电流','A')]:
            m = re.search(r'(?:'+pattern+r')[\s"=:：\[\]]+([-+]?\d+(?:\.\d+)?)\s*(m?'+unit+r')\b',line,re.I)
            if m:
                parts.append(m[1]+' '+m[2])
        fresh = when and 0 <= (now-when).total_seconds() <= 60
        field('电池上报记录','  ·  '.join(parts+[str(when or '时间未知')]))
        if fresh:
            row('battery','电池 BMS','ok','  ·  '.join(parts+[when.strftime('%H:%M:%S')]))
        else:
            row('battery','电池 BMS','unknown','仅有历史记录，详见主机信息')
        return
    row('battery','电池 BMS','unknown','网关日志中未找到可识别的电量记录')


def buses():
    nets = [d for d in (SYS/'class/net').glob('*') if (d/'device').exists() and read(d/'type')=='1' and not (d/'wireless').exists()]
    up = [d for d in nets if read(d/'carrier')=='1']
    row('net','有线网络','ok' if up else 'warn' if nets else 'unknown',
        '、'.join(d.name + ('  ·  '+read(d/'speed')+' Mb/s' if read(d/'speed').isdigit() else '') for d in up) or ('网线无载波' if nets else '未发现有线网卡'))
    can = SYS/'class/net/can0'
    flags = read(can/'flags')
    status = run('ip','-details','link','show','can0') if flags else ''
    state = re.search(r'can state ([A-Z-]+)',status)
    enabled = bool(flags and int(flags,16) & 1)
    row('can','CAN 总线','warn' if flags and (not enabled or (state and state[1] in ('BUS-OFF','STOPPED','ERROR-PASSIVE','ERROR-WARNING'))) else 'unknown',
        ('can0  ·  '+(state[1] if state else '已启用，节点未验证' if enabled else '未启用')) if flags else '主控系统未提供可读取的 can0 接口')
    spi = sorted(p.name for p in DEV.glob('spidev*'))
    row('spi','SPI 接口','ok' if 'spidev0.0' in spi else 'unknown', '已发现 spidev0.0' if 'spidev0.0' in spi else '未找到 spidev0.0，详见主机信息' if spi else '主控系统未提供可见的 SPI 设备节点')
    field('SPI 节点','、'.join(spi))
    serial = sorted(p.name for kind in ('ttyUSB*','ttyACM*') for p in DEV.glob(kind))
    field('USB 串口','、'.join(serial) or '无可见端口')
    for key,label,pattern in [('hand','灵巧手','brainco|dexterous.hand'),('gimbal','云台','gimbal|云台')]:
        ports = sorted(set(p.resolve().name for p in (DEV/'serial/by-id').glob('*')
                           if re.search(pattern,p.name,re.I) and p.resolve().name in serial))
        if ports:
            row(key,label,'ok','已识别串口：'+'、'.join(ports))
        else:
            row(key,label,'unknown','检测到串口，但设备标识无法对应到'+label if serial else '未发现 USB 串口，需核对选配')


def joints():
    # Only explicit boolean online/connected flags from current named joints count.
    arm = ['shoulder_pitch','shoulder_roll','shoulder_yaw','elbow','wrist_pitch','wrist_roll','wrist_yaw']
    leg = ['hip_pitch','hip_roll','hip_yaw','knee','ankle_pitch','ankle_roll']
    groups = [('la','左臂','left_',arm),('ra','右臂','right_',arm),
              ('waist','腰部','waist_',['yaw','roll','pitch']),
              ('ll','左腿','left_',leg),('rl','右腿','right_',leg)]
    recent = {}
    now = datetime.datetime.now()
    lines = gateway_lines()
    for line in reversed(lines or []):
        if '{' not in line or not ('"joints"' in line or '"motors"' in line):
            continue
        when = timestamp(line)
        if not when or not 0 <= (now-when).total_seconds() <= 10:
            continue
        try:
            obj = json.loads(line[line.index('{'):])
        except (ValueError, RecursionError):
            continue
        records = obj.get('joints', obj.get('motors'))
        if not isinstance(records,list):
            continue
        for rec in records:
            if not isinstance(rec,dict) or not isinstance(rec.get('name'),str):
                continue
            key = re.sub(r'_joint$', '',rec['name'].lower())
            state = rec.get('online', rec.get('connected'))
            if isinstance(state,bool):
                recent.setdefault(key,state)
    for key,label,prefix,expected in groups:
        names = [prefix+joint for joint in expected]
        offline = [n for n in names if recent.get(n) is False]
        online = sum(recent.get(n) is True for n in names)
        if offline:
            state, msg = 'bad', '离线：'+'、'.join(offline)
        elif online == len(names):
            state, msg = 'ok', '%d 个关节均有在线反馈' % online
        else:
            state = 'unknown'
            msg = ('仅 %d 个关节有在线反馈，信息不完整' % online) if online else (
                '无法读取网关日志，未获取到关节状态' if lines is None else '最近 10 秒未读到可识别的关节在线反馈')
        row(key,label+'关节',state,msg)


def main():
    for check, name in [(host,'主控'),(cameras,'相机'),(battery,'电池'),(buses,'接口'),(joints,'关节')]:
        try:
            check()
        except Exception as exc:
            row('error',name,'unknown','读取不完整 · '+type(exc).__name__)
    print('WLR_RESULT='+json.dumps(dict(rows=rows,info=info),ensure_ascii=True))


if __name__ == '__main__':
    main()

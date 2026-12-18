"""Read-only WLRobot inventory, sent to python3 -B over SSH."""
import datetime
import json
import math
import struct
import os
import re
import shutil
import socket
import subprocess
import sys
import ipaddress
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


def robot_model(requested='auto'):
    config = read(HOME/'install/etc/runtime.conf')
    task = re.search(r'''(?im)^\s*TASK\s*=\s*["']?(g1|o1)(?:_|[\s"']|$)''',config)
    detected = task[1].upper() if task else ''
    selected = requested if requested in ('G1','O1') else detected
    labels = {'G1':'宇树 G1','O1':'西湖 O1','':'未识别'}
    field('机器人机型',labels[selected])
    field('机型来源','手动选择' if requested in ('G1','O1') else '运行配置 TASK' if task else '未读取到机型，请手动选择')
    if selected and detected and selected!=detected:
        row('model','机型核对','warn','所选机型与运行配置 '+labels[detected]+' 不同')
    return selected


def network():
    endpoints = os.environ.get('SSH_CONNECTION','').split()
    if len(endpoints)==4:
        field('SSH 客户端 IP',str(ipaddress.ip_address(endpoints[0])))
        field('SSH 机器人 IP',str(ipaddress.ip_address(endpoints[2])))
    ips=[]
    for line in run('ip','-o','-4','addr','show','scope','global').splitlines():
        m=re.search(r'^\d+:\s+([\w.-]+)\s+inet\s+([\d.]+)/',line)
        if m and (SYS/'class/net'/m[1]/'device').exists():
            ips.append(str(ipaddress.IPv4Address(m[2])))
    field('机器人网卡 IP','、'.join(dict.fromkeys(ips)))


def host(profile=''):
    name = socket.gethostname()
    model = read('/proc/device-tree/model')
    row('host', '主控电脑', 'ok', name + '  ·  SSH 已连接')
    field('主机名称', name)
    field('计算平台', model)
    sn = run('o1', '-getinfo', '-sn') if profile=='O1' else ''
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


def log_tail(path):
    try:
        with path.open('rb') as f:
            f.seek(max(0, os.fstat(f.fileno()).st_size - 262144))
            log = f.read().decode('utf8','replace')
    except OSError:
        return None
    return log.splitlines()


def gateway_lines():
    return log_tail(HOME/'WLR_Node_Gate/log/WLR_Node_Gate.log')


def timestamp(line):
    stamp = re.search(r'(\d{4}[-/]\d\d[-/]\d\d)[ T](\d\d:\d\d:\d\d)', line)
    if stamp:
        try:
            return datetime.datetime.strptime(stamp[1].replace('/','-')+' '+stamp[2], '%Y-%m-%d %H:%M:%S')
        except ValueError:
            pass
    return None


HAND_SIDES = [('left', 'leftHand', '左灵巧手'), ('right', 'rightHand', '右灵巧手')]
HAND_STATE = struct.Struct('<H2x6H6h6h6B2x')  # sequence, position, speed, effort, status


def live_hand(key, label, samples):
    # Only raw BrainCoHandState frames. The teleop bridge can echo commands
    # as MotorStates even with no hardware feedback.
    if isinstance(samples, str) or not samples:
        row(key, label, 'unknown', samples or '未收到该侧驱动的实时反馈')
        return
    if len(samples) < 3 or any(len(data) != HAND_STATE.size for data in samples):
        row(key, label, 'unknown', '实时帧不足或格式不符')
        return
    frames = [HAND_STATE.unpack(data) for data in samples]
    seq = [f[0] for f in frames]
    # Allow normal sequence rollover and skipped samples. No motion is required.
    if not all(0 < (b-a) % 65536 < 32768 for a, b in zip(seq, seq[1:])):
        row(key, label, 'unknown', '实时反馈序号停滞或乱序')
        return
    if any(max(f[1:7]) > 1000 or not any(f[1:19]) for f in frames):
        row(key, label, 'unknown', '电机反馈为空或位置超出范围')
        return
    row(key, label, 'ok', '实时反馈  ·  6 路电机  ·  %d 帧' % len(frames))
    field(label+'实时数据', '帧序号 %d → %d  ·  电机状态码 %s' %
          (seq[0], seq[-1], ' / '.join(map(str, frames[-1][19:25]))))


def hands(snapshot=None):
    if snapshot and any(snapshot.get(key) is not None for _, key, _ in HAND_SIDES):
        # Never replace a missing side with an old successful log record.
        for _, key, label in HAND_SIDES:
            live_hand(key, label, snapshot.get(key))
        return
    # Do not open serial ports. A USB bridge alone is not proof of a hand.
    lines=log_tail(HOME/'dexterous_hand/log/hand.log')
    now=datetime.datetime.now()
    ports, events = {}, {}
    for line in lines or []:
        if 'scan done:' in line:
            ports.clear()
            events.clear()
            for side,dev in re.findall(r'(left|right)=/dev/(tty(?:ACM|USB)\d+)\b',line,re.I):
                ports[side.lower()]=dev
        side_tag=re.search(r'\[(Left|Right)BrainCoHand\]',line,re.I)
        if not side_tag:
            continue
        side=side_tag[1].lower()
        port=re.search(r'\bport=/dev/(tty(?:ACM|USB)\d+)\b',line)
        if port:
            ports[side]=port[1]
            events.pop(side,None)
        if re.search(r'\b(disconnected|offline|disconnect|connection lost|device removed|no such device)\b|已断开|掉线',line,re.I):
            events[side]=('bad',timestamp(line))
        elif re.search(r'\bstate\s+slave=(?:0x[0-9a-f]+|\d+)\s+cmdq:.*\bdq:.*\btau:.*\bmot:',line,re.I):
            events[side]=('ok',timestamp(line))
        elif re.search(r'\[ERROR\s*\]|\btimeout\b',line,re.I):
            events[side]=('warn',timestamp(line))
    uptime=read('/proc/uptime').split()
    window=min(65,float(uptime[0])+1) if uptime else 65
    for side,key,label in HAND_SIDES:
        port=ports.get(side)
        state,when=events.get(side,('unknown',None))
        prefix=(port or 'BrainCo')+'  ·  '
        if when is None or not 0 <= (now-when).total_seconds() <= window:
            state='unknown'
            msg='未读取到 BrainCo 驱动日志' if lines is None else (
                '上报已过期或时间异常' if when else '无近期独立状态上报')
        elif state=='bad':
            msg='驱动报告断开  '+when.strftime('%H:%M:%S')
        elif state=='warn':
            msg='驱动报错，请复查'
        elif port and not (DEV/port).exists():
            state,msg='warn','串口已消失，请复查'
        else:
            msg='驱动日志  '+when.strftime('%H:%M:%S')
        row(key,label,state,(prefix if port or when else '')+msg)
        if when:
            field(label+'最近记录',prefix+str(when))


def mocap():
    now=datetime.datetime.now()
    for line in reversed(gateway_lines() or []):
        m=re.search(r'MocapUE message receive frequency:\s*([\d.]+)\s*Hz',line)
        if not m:
            continue
        when=timestamp(line)
        if when and 0 <= (now-when).total_seconds() <= 10:
            rate=float(m[1])
            row('mocap','动捕数据','ok' if rate>0 else 'warn','网关接收 %.1f Hz  ·  %s' % (rate,when.strftime('%H:%M:%S')))
            field('动捕网关','%.1f Hz' % rate)
            return
        break
    row('mocap','动捕数据','unknown','近 10 秒无网关接收频率记录')


def heartbeat():
    for line in reversed(gateway_lines() or []):
        if 'Model heartbeat received. The model is currently in a running state.' in line:
            when=timestamp(line)
            if when and 0 <= (datetime.datetime.now()-when).total_seconds() <= 10:
                row('heartbeat','模型心跳','ok','网关最近收到心跳  ·  '+when.strftime('%H:%M:%S'))
            break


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
    serial = sorted(p.name for kind in ('ttyUSB*','ttyACM*') for p in DEV.glob(kind))
    field('USB 串口','、'.join(serial) or '无可见端口')


def joints(profile=''):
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
        elif online == len(names) and profile in ('G1','O1'):
            state, msg = 'ok', '%d 个关节均有在线反馈' % online
        else:
            state = 'unknown'
            msg = ('仅 %d 个关节有在线反馈，信息不完整' % online) if online else (
                '无法读取网关日志，未获取到关节状态' if lines is None else '最近 10 秒未读到可识别的关节在线反馈')
        row(key,label+'关节',state,msg)


# Unitree G1, 29-DOF configuration. The remaining six LowState slots are reserved.
_G1_ARM = ('肩俯仰', '肩侧摆', '肩旋转', '肘', '腕旋转', '腕俯仰', '腕侧摆')
_G1_LEG = ('髋俯仰', '髋侧摆', '髋旋转', '膝', '踝俯仰', '踝侧摆')
G1_GROUPS = [('la', '左臂', 15, _G1_ARM), ('ra', '右臂', 22, _G1_ARM),
             ('waist', '腰部', 12, ('旋转', '侧摆', '俯仰')),
             ('ll', '左腿', 0, _G1_LEG), ('rl', '右腿', 6, _G1_LEG)]


def dds_samples():
    """Read only fixed-size, little-endian G1 state topics. No DDS writers."""
    import ctypes as c
    import time
    from collections import deque

    config = Path.home()/'cyclonedds_ws/cyclonedds.xml'
    if config.is_file():
        os.environ.setdefault('CYCLONEDDS_URI', config.as_uri())
    lib = c.CDLL('/usr/local/lib/libddsc.so.0')
    U, I, P, S = c.c_uint32, c.c_int32, c.c_void_p, c.c_char_p

    # Cyclone DDS 0.10 dds_topic_descriptor_t, no keys or XTypes metadata.
    class TypeMeta(c.Structure):
        _fields_ = [('data', P), ('size', U)]

    class Descriptor(c.Structure):
        _fields_ = [('size', U), ('align', U), ('flags', U), ('nkeys', U),
                    ('typename', S), ('keys', P), ('nops', U), ('ops', c.POINTER(U)),
                    ('meta', S), ('type_info', TypeMeta), ('mapping', TypeMeta), ('restrict', U)]

    class SampleInfo(c.Structure):
        _fields_ = [('sample_state', I), ('view_state', I), ('instance_state', I),
                    ('valid', c.c_bool), ('timestamp', c.c_int64), ('handle', c.c_uint64),
                    ('publication', c.c_uint64), ('counts', U*5)]

    def api(name, *types):
        func = getattr(lib, 'dds_'+name)
        func.argtypes, func.restype = types, I
        return func

    def checked(value):
        if value < 0:
            raise RuntimeError('DDS error %d' % value)
        return value

    topic = api('create_topic', I, P, S, P, P)
    reader = api('create_reader', I, I, P, P)
    take = api('take', I, P, P, c.c_size_t, U)
    publishers = api('get_matched_publications', I, P, c.c_size_t)
    delete = api('delete', I)
    participant = checked(api('create_participant', U, P, P)(0, None, None))
    streams, result = {}, {}
    topics = [('bmsstate', 'rt/lf/bmsstate', 'unitree_hg::msg::dds_::BmsState_', 164),
              ('lowstate', 'rt/lf/lowstate', 'unitree_hg::msg::dds_::LowState_', 2088)]
    for side, key, _ in HAND_SIDES:
        topics.append((key, 'rt/brainco_'+side+'_handstate',
                       'agile::msg::dds_::BrainCoHandState_', HAND_STATE.size))
    try:
        for name, path, kind, size in topics:
            # DDS_OP_ADR | DDS_OP_TYPE_ARR | DDS_OP_SUBTYPE_1BY, then DDS_OP_RTS.
            # Keep the serialized field offsets, not the padded C++ object layout.
            ops = (U*4)(0x01080100, 0, size, 0)
            desc = Descriptor(size, 4, 16, 0, kind.encode(), None, 2, ops, b'')
            obj = topic(participant, c.byref(desc), path.encode(), None, None)
            handle = reader(participant, obj, None, None) if obj >= 0 else obj
            if handle < 0:
                result[name] = '无法订阅状态话题'
                continue
            buf = c.create_string_buffer(size)
            streams[name] = (handle, desc, buf, P(c.addressof(buf)), deque(maxlen=6))
        info = SampleInfo()
        deadline = time.monotonic()+2.0
        while time.monotonic() < deadline:
            for name, (handle, desc, buf, ptr, samples) in streams.items():
                if name in result:
                    continue
                received = take(handle, c.byref(ptr), c.byref(info), 1, 1)
                if received < 0:
                    result[name] = 'DDS 状态读取失败'
                elif received and info.valid:
                    samples.append((time.monotonic(), info.publication, buf.raw))
            time.sleep(.02)
        for name, (handle, desc, buf, ptr, samples) in streams.items():
            if name in result:
                continue
            count = publishers(handle, None, 0)
            if count < 0:
                result[name] = '无法核对发布源'
            elif count == 0 and not samples and name.endswith('Hand'):
                result[name] = None  # Legacy drivers may only have hand.log.
            elif count > 1 or len({pub for _, pub, _ in samples}) > 1:
                result[name] = '存在多个发布源，无法确定机器人'
            elif not count or len(samples) < 2 or time.monotonic()-samples[-1][0] > .6:
                result[name] = '未收到连续的实时数据'
            else:
                result[name] = [data for _, _, data in samples]
        return result
    finally:
        delete(participant)


def dds_worker(pipe):
    # Keep native DDS loading, cleanup and any version mismatch out of the SSH probe.
    try:
        import resource
        resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
        pipe.send(dds_samples())
    except OSError:
        pipe.send('无法加载 Cyclone DDS 运行库')
    except Exception as exc:
        pipe.send('DDS 读取失败 · '+type(exc).__name__)
    finally:
        pipe.close()


def g1_snapshot():
    import multiprocessing
    if sys.byteorder != 'little' or not Path('/usr/local/lib/libddsc.so.0').is_file():
        return '未找到兼容的 Cyclone DDS 运行库'
    context = multiprocessing.get_context('fork')
    rx, tx = context.Pipe(duplex=False)
    proc = context.Process(target=dds_worker, args=(tx,))
    try:
        proc.start()
        tx.close()
        return rx.recv() if rx.poll(5) else 'DDS 读取超时'
    except (EOFError, OSError):
        return 'DDS 读取进程不可用'
    finally:
        rx.close()
        tx.close()
        if proc.pid is not None:
            proc.join(.2)
            if proc.is_alive():
                proc.kill()
                proc.join()


def g1_crc(data):
    # Unitree CRC-32, MSB first for each little-endian 32-bit word, no final XOR.
    crc = 0xffffffff
    for (word,) in struct.iter_unpack('<I', data):
        crc ^= word
        for _ in range(32):
            crc = ((crc << 1) & 0xffffffff) ^ (0x04c11db7 if crc & 0x80000000 else 0)
    return crc


def g1_frame(data):
    if len(data) != 2088:
        return None
    # CDR packs the first motor mode right after IMU temperature. CRC covers
    # the aligned C++ representation (two bytes before mode, three after).
    frame = data[:70]+b'\0\0'+data[70:71]+b'\0\0\0'+data[72:]
    if g1_crc(frame[:-4]) != struct.unpack_from('<I', frame, 2088)[0]:
        return None
    return frame


def g1_battery(samples):
    if isinstance(samples, str):
        row('battery', '电池 BMS', 'unknown', 'G1 电池 · '+samples)
        return
    data = samples[-1]
    if len(data) != 164 or data[100] > 100:
        row('battery', '电池 BMS', 'unknown', 'G1 电池数据格式不符')
        return
    voltage, current = struct.unpack_from('<I', data, 84)[0], struct.unpack_from('<i', data, 96)[0]
    cells = [v for v in struct.unpack_from('<40H', data, 4) if v]
    if not cells or not 0 < voltage < 100000 or abs(sum(cells)-voltage) > voltage*.1:
        row('battery', '电池 BMS', 'unknown', 'G1 电池电压与电芯数据无法核对')
        return
    row('battery', '电池 BMS', 'ok', '%d%%  ·  %.2f V  ·  %.2f A' % (data[100], voltage/1000, current/1000))
    temps = [t for t in struct.unpack_from('<12h', data, 102) if t]
    details = ['循环 %d 次' % struct.unpack_from('<H', data, 126)[0], '%d 节有电压反馈' % len(cells)]
    if 0 < data[101] <= 100:
        details.insert(0, '健康度 %d%%' % data[101])
    if temps:
        details.append('%d～%d °C' % (min(temps), max(temps)))
    field('G1 电池详情', '  ·  '.join(details))


def g1_joints(samples):
    reason = samples if isinstance(samples, str) else ''
    if not reason:
        frames = [g1_frame(s) for s in samples]
        if None in frames:
            reason = '状态帧长度或 CRC 校验不通过'
        elif len({struct.unpack_from('<I', f, 12)[0] for f in frames}) < 2:
            reason = '状态帧计数未更新'
        else:
            field('G1 关节数据', '最近 %d 帧通过 CRC 校验  ·  29 关节配置' % len(frames))
    for key, label, offset, names in G1_GROUPS:
        if reason:
            row(key, label+'关节', 'unknown', 'G1 关节 · '+reason)
            continue
        missing, errors, temps = [], [], []
        for index, name in enumerate(names, offset):
            records = [struct.unpack_from('<B3x4f2hf3I', frame, 72+index*56) for frame in frames]
            codes = sorted({m[-1] for m in records if m[-1]})
            if codes:
                errors.append(name+' '+','.join('0x%X' % code for code in codes))
            # Mode, supply voltage, finite position/velocity/acceleration/torque.
            # A stationary joint need not change position between samples.
            if not all(m[0] and 0 < m[7] < 100 and all(math.isfinite(v) for v in m[1:5]) for m in records):
                missing.append(name)
            else:
                temps.extend(records[-1][5:7])
        detail = ['%d/%d 有反馈' % (len(names)-len(missing), len(names))]
        if temps:
            detail.append('%d～%d °C' % (min(temps), max(temps)))
        if missing:
            detail.append('反馈不足：'+'、'.join(missing))
        if errors:
            detail.append('状态码：'+'、'.join(errors))
        elif not missing:
            detail.append('故障码 0')
        state = 'ok'
        if errors:
            state = 'bad'
        elif missing:
            state = 'warn' if temps else 'unknown'
        row(key, label+'关节', state, '  ·  '.join(detail))


def device_checks(profile):
    if profile != 'G1':
        return battery, lambda: joints(profile), hands
    try:
        snapshot = g1_snapshot()
    except Exception as exc:
        snapshot = 'DDS 不可用 · '+type(exc).__name__
    if isinstance(snapshot, str):
        snapshot = dict(bmsstate=snapshot, lowstate=snapshot)
    for topic in ('bmsstate', 'lowstate'):
        data = snapshot[topic]
        field('G1 '+('电池' if topic=='bmsstate' else '关节')+'来源',
              '/lf/'+topic+'  ·  '+(data if isinstance(data, str) else '已收到实时数据'))
    return (lambda: g1_battery(snapshot['bmsstate']), lambda: g1_joints(snapshot['lowstate']),
            lambda: hands(snapshot))


def main():
    profile=robot_model(sys.argv[1] if len(sys.argv)>1 else 'auto')
    check_battery, check_joints, check_hands = device_checks(profile)
    for check, name in [(lambda:host(profile),'主控'),(network,'网络地址'),(cameras,'相机'),(check_hands,'灵巧手'),
                        (mocap,'动捕数据'),(heartbeat,'模型心跳'),(check_battery,'电池'),(buses,'接口'),(check_joints,'关节')]:
        try:
            check()
        except Exception as exc:
            row('error',name,'unknown','读取不完整 · '+type(exc).__name__)
    print('WLR_RESULT='+json.dumps(dict(rows=rows,info=info),ensure_ascii=True))


if __name__ == '__main__':
    main()

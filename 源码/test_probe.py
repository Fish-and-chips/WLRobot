import datetime
import json
import tempfile
from pathlib import Path
from unittest.mock import patch

import probe


def states():
    return {row['key']:row['state'] for row in probe.rows}


def file(path, value):
    path.parent.mkdir(exist_ok=True, parents=True)
    path.write_text(value, encoding='utf8')


with tempfile.TemporaryDirectory() as work:
    root = Path(work)
    probe.HOME, probe.DEV, probe.SYS = root/'log',root/'dev',root/'sys'
    log = probe.HOME/'WLR_Node_Gate/log/WLR_Node_Gate.log'
    now = datetime.datetime.now()
    stamp = now.strftime('%Y-%m-%d %H:%M:%S')
    old = (now-datetime.timedelta(seconds=90)).strftime('%Y-%m-%d %H:%M:%S')
    file(log, stamp+' BMS soc: 87% voltage: 52.7 V current: 7 A')
    probe.battery()
    assert states()['battery']=='ok' and '52.7 V' in probe.rows[-1]['detail']
    file(log, old+' BMS soc: 87%')
    probe.battery()
    assert states()['battery']=='unknown' and '87' not in probe.rows[-1]['detail']
    file(log, stamp+' BMS soc: 118%')
    probe.battery()
    assert states()['battery']=='unknown'
    motors = [{'name':'left_'+key+'_joint','online':True} for key in
              ['hip_roll','hip_pitch','hip_yaw','knee','ankle_pitch','ankle_roll']]
    motors.extend([{'name':'right_knee','connected':False},{'name':'left_elbow','connected':True}])
    msg = ' '+json.dumps({'joints':motors})
    file(log,stamp+msg)
    probe.joints()
    assert states()['ll']=='ok' and states()['rl']=='bad' and states()['la']=='unknown'
    file(log,old+msg)
    probe.joints()
    assert states()['ll']==states()['rl']=='unknown'
    port = probe.SYS/'bus/usb/devices/2-2'
    file(port/'idVendor','8086')
    file(port/'idProduct','0b07')
    probe.cameras()
    assert states()['depth']=='warn' and states()['usbscan']=='ok'
    # Emulate the resolved Linux sysfs links without needing Windows symlink permissions.
    original = Path.resolve
    def resolve(p, *args, **kwargs):
        if p.name.startswith('video'):
            parent=hands.get(p.name,port)
            return original(parent)/'uvc'/p.name
        return original(p,*args,**kwargs)
    hands={'video12':port.parent/'1-3.4','video14':port.parent/'1-3.3'}
    for d in hands.values():
        file(d/'idVendor','0bda')
        file(d/'idProduct','5883')
        file(d/'serial','TEST-SAME-USB')
        file(d/'product','USB Camera')
    for number,index in [(6,0),(8,2),(10,0),(11,1),(12,0),(14,0)]:
        file(probe.SYS/('class/video4linux/video%d'%number)/'index',str(index))
        file(probe.DEV/('video%d'%number),'')
    with patch.object(Path,'resolve',resolve):
        probe.cameras()
    assert states()['depth']=='ok' and 'video11' not in next(i for i in reversed(probe.rows) if i['key']=='depth')['detail']
    assert states()['usb:1-3.4']==states()['usb:1-3.3']=='ok'
    file(port/'idProduct','0b3a')
    file(port/'serial','TEST-HEAD-0001')
    hub=port.parent/'1-3'
    file(hub/'idVendor','05e3')
    file(hub/'idProduct','0626')
    file(hub/'bDeviceClass','09')
    file(hub/'product','USB Camera Hub')
    with patch.object(Path,'resolve',resolve):
        probe.cameras()
    assert states()['depth']=='ok' and 'usb:1-3' not in states()
    assert any(i['label']=='头部相机型号' and i['detail']=='D435i' for i in probe.info)
    (probe.DEV/'video12').unlink()
    with patch.object(Path,'resolve',resolve):
        probe.cameras()
    assert states()['usb:1-3.4']=='warn' and states()['usb:1-3.3']=='ok'
    (port/'idVendor').unlink()
    probe.cameras()
    assert states()['depth']=='bad'
    print('PASS: D435, identical hand cameras on different ports, missing video node and missing head.')
    file(probe.SYS/'class/net/can0/flags','0x80')
    file(probe.DEV/'ttyUSB0','')
    with patch.object(probe,'run',return_value=''):
        probe.buses()
    assert states()['can']=='warn' and states()['hand']==states()['gimbal']=='unknown'
    print('PASS: battery, late records, partial and offline joints, USB mapping, serial and CAN.')

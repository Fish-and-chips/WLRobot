import datetime
import json
import struct
import tempfile
from pathlib import Path
from unittest.mock import patch

import probe


def states():
    return {row['key']:row['state'] for row in probe.rows}


def file(path, value):
    path.parent.mkdir(exist_ok=True, parents=True)
    path.write_text(value, encoding='utf8')


def lowstate(tick, fault=None, absent=None):
    frame = bytearray(2092)
    struct.pack_into('<I', frame, 12, tick)
    for i in range(29):
        if i != absent:
            struct.pack_into('<B3x4f2hf3I', frame, 72+i*56, 1, .25, 0, 0, 1.5,
                             30, 31+i, 49., 0, 0, 0x80 if i == fault else 0)
    struct.pack_into('<I', frame, 2088, probe.g1_crc(frame[:-4]))
    return bytes(frame[:70]+frame[72:73]+frame[75:])


def test_g1():
    bms = bytearray(164)
    struct.pack_into('<13H', bms, 4, *([3800]*13))
    struct.pack_into('<I8xiBB2h', bms, 84, 49400, -2700, 58, 92, 30, 34)
    struct.pack_into('<H', bms, 126, 13)
    first, second = lowstate(100), lowstate(150)
    with patch.object(probe, 'g1_snapshot', return_value=dict(bmsstate=[bms, bms], lowstate=[first, second])) as sample:
        assert probe.device_checks('O1')[0] is probe.battery
        assert probe.device_checks('O1')[2] is probe.hands
        sample.assert_not_called()
        for check in probe.device_checks('G1')[:2]:
            check()
        sample.assert_called_once()
    assert len(probe.rows)==6 and all(i['state']=='ok' for i in probe.rows)
    assert '58%' in probe.rows[0]['detail'] and '-2.70 A' in probe.rows[0]['detail']
    assert any('92%' in i['detail'] and '13 次' in i['detail'] for i in probe.info)
    assert '7/7' in probe.rows[1]['detail'] and '3/3' in probe.rows[3]['detail']
    probe.g1_joints([first, lowstate(200, fault=3, absent=22)])
    assert states()['ll']=='bad' and states()['ra']=='warn' and states()['rl']=='ok'
    assert '膝 0x80' in probe.rows[-2]['detail'] and '6/7' in probe.rows[-4]['detail']
    for invalid in [first, second[:-1], second[:80]+b'X'+second[81:]]:
        probe.g1_joints([first, invalid])
        assert all(i['state']=='unknown' for i in probe.rows[-5:])
    probe.g1_battery([bytes(164)])
    assert states()['battery']=='unknown'
    with patch.object(probe, 'g1_snapshot', return_value=dict(bmsstate=[bms,bms], lowstate='未收到连续的实时数据')):
        for check in probe.device_checks('G1')[:2]:
            check()
    assert states()['battery']=='ok' and states()['waist']=='unknown'
    with patch.object(probe, 'g1_snapshot', side_effect=OSError()):
        for check in probe.device_checks('G1')[:2]:
            check()
    assert all(i['state']=='unknown' for i in probe.rows[-6:])
    probe.rows.clear()
    probe.info.clear()
    print('PASS: G1 BMS, 29 motors, partial feedback, fault, CRC, stale tick, missing DDS and O1 isolation.')


test_g1()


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
    probe.joints('O1')
    assert states()['ll']=='ok' and states()['rl']=='bad' and states()['la']=='unknown'
    probe.joints('G1')
    assert states()['ll']=='ok' and states()['rl']=='bad'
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
    net = probe.SYS/'class/net/eth0'
    file(net/'device/present','')
    file(net/'type','1')
    file(net/'carrier','1')
    file(net/'speed','1000')
    file(probe.DEV/'ttyUSB0','')
    start = len(probe.rows)
    probe.buses()
    assert [item['key'] for item in probe.rows[start:]] == ['net']
    assert states()['net']=='ok' and '1000 Mb/s' in probe.rows[-1]['detail']
    assert probe.info[-1]['label']=='USB 串口' and 'ttyUSB0' in probe.info[-1]['detail']
    profile=probe.HOME/'install/etc/runtime.conf'
    file(profile,'TASK=g1_stable_mocap\n')
    assert probe.robot_model()=='G1'
    assert probe.robot_model('O1')=='O1' and states()['model']=='warn'
    file(profile,'TASK=o1_eman')
    assert probe.robot_model()=='O1'
    with patch.dict(probe.os.environ,{'SSH_CONNECTION':'192.0.2.1 39412 192.0.2.2 22'}),patch.object(probe,'run',return_value='2: eth0 inet 192.0.2.2/24\n2: eth0 inet 198.51.100.2/24\n3: docker0 inet 172.17.0.1/16'):
        probe.network()
    assert probe.info[-1]['detail']=='192.0.2.2、198.51.100.2'
    file(log,stamp+' MocapUE message receive frequency: 49.990 Hz')
    probe.mocap()
    assert states()['mocap']=='ok'
    file(log,old+' MocapUE message receive frequency: 50.0 Hz')
    probe.mocap()
    assert states()['mocap']=='unknown'
    hands_log=probe.HOME/'dexterous_hand/log/hand.log'
    probe.hands()
    assert states()['leftHand']==states()['rightHand']=='unknown'
    scan='scan done: left=/dev/ttyACM3 right=/dev/ttyACM0 ec=0\n'
    for p in ('ttyACM3','ttyACM0'):
        file(probe.DEV/p,'')
    left=' [LeftBrainCoHand] state slave=0x7E cmdq: 3 dq: 0 tau: 1 mot: 0\n'
    right=' [RightBrainCoHand] state slave=0x7F cmdq: 3 dq: 0 tau: 1 mot: 0\n'
    file(hands_log,scan+stamp+left+stamp+right)
    probe.hands()
    assert states()['leftHand']==states()['rightHand']=='ok'
    def hand_frame(seq):
        return struct.pack('<H2x6H6h6h6B2x', seq, 400, 399, 50, 50, 50, 50, *([0]*18))
    # Position and effort can remain constant without losing communication.
    live = [hand_frame(i) for i in (65534, 65535, 0, 2, 3, 4)]
    with patch.object(probe, 'g1_snapshot', return_value=dict(
            bmsstate='无数据', lowstate='无数据', leftHand=live, rightHand=live)) as sample:
        probe.device_checks('G1')[2]()
        sample.assert_called_once()
    assert all(r['state']=='ok' and '实时反馈' in r['detail'] for r in probe.rows[-2:])
    assert '65534 → 4' in probe.info[-1]['detail']
    for missing in (None, '存在多个发布源', live[:1], live[:2]+[b'x'], [live[0]]*6,
                    live[::-1], [struct.pack('<H46x', i) for i in range(5)]):
        probe.hands(dict(leftHand=missing, rightHand=live))
        assert states()['leftHand']=='unknown' and states()['rightHand']=='ok'
    probe.hands(dict(leftHand=live, rightHand=None))
    assert states()['leftHand']=='ok' and states()['rightHand']=='unknown'
    probe.hands(dict(leftHand=None, rightHand=None))
    assert all(r['state']=='ok' and '驱动日志' in r['detail'] for r in probe.rows[-2:])
    print('PASS: stationary hands, raw feedback, sequence rollover, stale/invalid samples, side isolation and legacy fallback.')
    file(hands_log,scan+stamp+left+stamp+right+stamp+' [LeftBrainCoHand] disconnected')
    probe.hands()
    assert states()['leftHand']=='bad' and states()['rightHand']=='ok'
    file(hands_log,scan+old+left+stamp+right)
    (probe.DEV/'ttyACM0').unlink()
    probe.hands()
    assert states()['leftHand']=='unknown' and states()['rightHand']=='warn'
    print('PASS: G1/O1, dual IP, mocap, two hands, one offline, stale state and missing port.')
    print('PASS: battery, late records, partial and offline joints, USB mapping, serial and Ethernet.')

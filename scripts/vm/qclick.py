#!/usr/bin/env python3
# usage: python3 qclick.py <x> <y> [W H] [move|right]   (screen pixels of the VM console); runs on pve2
# move: move the pointer only. right: a right click.
# VMID=<id> sets the VM (default 102). W H are the console size (VM 102: 1024 768; VM 103: 1280 800).
import json, os, socket, sys, time
a = [v for v in sys.argv[1:] if v not in ('move', 'right')]; move_only = 'move' in sys.argv[1:]
button = 'right' if 'right' in sys.argv[1:] else 'left'
x, y = float(a[0]), float(a[1])
W = float(a[2]) if len(a) > 2 else 1024; H = float(a[3]) if len(a) > 3 else 768
s = socket.socket(socket.AF_UNIX); s.connect('/var/run/qemu-server/%s.qmp' % os.environ.get('VMID', '102')); f = s.makefile('rw')
def cmd(c):
    f.write(json.dumps(c) + '\n'); f.flush()
    while True:
        r = json.loads(f.readline())
        if 'return' in r or 'error' in r: return r
f.readline(); cmd({'execute': 'qmp_capabilities'})
ax, ay = int(x * 32767 / W), int(y * 32767 / H)
cmd({'execute': 'input-send-event', 'arguments': {'events': [{'type': 'abs', 'data': {'axis': 'x', 'value': ax}}, {'type': 'abs', 'data': {'axis': 'y', 'value': ay}}]}})
if not move_only:
    time.sleep(0.1)
    for down in (True, False):
        print(cmd({'execute': 'input-send-event', 'arguments': {'events': [{'type': 'btn', 'data': {'down': down, 'button': button}}]}}))
        time.sleep(0.1)

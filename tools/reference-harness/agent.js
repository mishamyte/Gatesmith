// Frida 17 agent for Matrix_config_v15.exe: replaces the original's serial port with a simulated reader.
//
// Safety: every real COM port is reported as absent (its CreateFileW path is swapped for a name that does not
// exist), so the original cannot list, open or send a byte to real hardware. Only the configured port name opens, and it
// opens NUL: writes go nowhere, and the serial calls on that handle are answered here.
//
// Only Interceptor.attach is used, never replace: the real call always runs (on NUL), and onLeave fixes up
// results. Replacing WriteFile process-wide deadlocks, because Frida's own messaging calls it too.
//
// The simulator answers normal-mode frames (02 TT LEN CMD …) from the scenario configuration, set through
// rpc.exports.configure() before the original is resumed. Events go to the host as {ev, hex, …} messages, in the same
// shape as tools/frida_v15.py captures, so the test fixtures read both.
'use strict';

const kb = Process.getModuleByName('kernelbase.dll');
const k32 = Process.getModuleByName('kernel32.dll');
const exp = name => kb.findExportByName(name) ?? k32.getExportByName(name);

const PURGE_RXCLEAR = 0x8;
const NUL = Memory.allocUtf16String('\\\\.\\NUL');
const ABSENT = Memory.allocUtf16String('\\\\.\\GatesmithHiddenPort');

let cfg = null;          // scenario: { port, version, params, filters, mode, status, silent }
const sim = new Set();   // open handles of the simulated port (as strings)
let rx = [];             // bytes waiting for the original's ReadFile
let dcb = { baud: 9600, flags: 1, byteSize: 8, parity: 0, stopBits: 0 };
let timeouts = [0, 0, 0, 0, 0];

const hex = bytes => Array.from(bytes, b => b.toString(16).toUpperCase().padStart(2, '0')).join(' ');
const parseHex = s => (s ?? '').split(/\s+/).filter(x => x).map(x => parseInt(x, 16));
const isSim = h => sim.has(h.toString());

function frame(cmd, status, data) {
  const f = [0x02, 0x07, data.length + 7, cmd, status, ...data];
  const s = f.reduce((a, b) => a + b, 0);
  f.push(s & 0xff, (s >> 8) & 0xff);
  return f;
}

// The simulated reader: one reply per request frame, from the scenario.
function respond(tx) {
  if (tx.length < 6 || tx[0] !== 0x02) {
    send({ ev: 'note', text: 'not a normal-mode frame: no reply' });
    return;
  }
  const len = tx[2];
  const sum = tx.slice(0, len - 2).reduce((a, b) => a + b, 0) & 0xffff;
  const wire = tx[len - 2] | (tx[len - 1] << 8);
  if (len !== tx.length || sum !== wire) {
    send({ ev: 'note', text: `the original sent a malformed frame (len ${len} of ${tx.length}, sum ${sum} vs ${wire})` });
  }
  const cmd = tx[3];
  const key = cmd.toString(16).toUpperCase().padStart(2, '0');
  if ((cfg.silent ?? []).includes(key)) {
    send({ ev: 'note', text: `scenario: no reply to ${key}` });
    return;
  }
  if (![0x1C, 0x1D, 0x1E, 0x1F, 0x28, 0x2A, 0x2B, 0x2C, 0x5E, 0xE0].includes(cmd)) {
    send({ ev: 'note', text: `unknown command ${key}: no reply` });
    return;
  }

  const table = { 0x28: cfg.version, 0x2A: cfg.params, 0x2B: cfg.filters, 0x1D: cfg.mode };
  let data = parseHex(table[cmd]);
  let status = 0x55;
  if (cmd === 0x2B && cfg.filters == null) status = 0x02;
  if (cmd === 0x5E) status = 0x02;
  if (cfg.status && cfg.status[key] !== undefined) status = parseInt(cfg.status[key], 16);
  if (status !== 0x55) data = [];
  rx.push(...frame(cmd, status, data));
}

Interceptor.attach(exp('CreateFileW'), {
  onEnter(args) {
    const path = args[0].isNull() ? '' : (args[0].readUtf16String() ?? '');
    const m = /^(?:\\\\\.\\)?(COM\d+)$/i.exec(path);
    this.simPort = null;
    if (!m) return;
    if (cfg !== null && m[1].toUpperCase() === cfg.port) {
      this.simPort = m[1];
      args[0] = NUL;
    } else {
      args[0] = ABSENT;   // fails with ERROR_FILE_NOT_FOUND: the real port is never opened
    }
  },
  onLeave(ret) {
    if (this.simPort === null) return;
    if (ret.equals(ptr(0).sub(1))) {
      send({ ev: 'open', path: this.simPort, ok: false });
      return;
    }
    sim.add(ret.toString());
    rx = [];
    send({ ev: 'open', path: this.simPort, ok: true, h: ret.toString() });
  },
});

Interceptor.attach(exp('CloseHandle'), {
  onEnter(args) {
    if (sim.delete(args[0].toString())) send({ ev: 'close', h: args[0].toString() });
  },
});

Interceptor.attach(exp('WriteFile'), {
  onEnter(args) {
    if (!isSim(args[0])) return;
    const n = args[2].toUInt32();
    const tx = Array.from(new Uint8Array(args[1].readByteArray(n)));
    send({ ev: 'tx', n, hex: hex(tx) });
    respond(tx);
  },
});

Interceptor.attach(exp('ReadFile'), {
  onEnter(args) {
    this.sim = isSim(args[0]);
    if (!this.sim) return;
    this.buf = args[1];
    this.want = args[2].toUInt32();
    this.got = args[3];
  },
  onLeave(ret) {
    if (!this.sim) return;
    const chunk = rx.splice(0, this.want);
    if (chunk.length > 0) this.buf.writeByteArray(chunk);
    if (!this.got.isNull()) this.got.writeU32(chunk.length);
    ret.replace(1);
    send({ ev: 'rx', want: this.want, n: chunk.length, ok: true, hex: hex(chunk) });
  },
});

// Serial-only calls fail on NUL: on the simulated handle, answer them after the real call returns.
function serialCall(name, handle) {
  Interceptor.attach(exp(name), {
    onEnter(args) {
      this.sim = isSim(args[0]);
      this.args = [args[0], args[1]];
    },
    onLeave(ret) {
      if (!this.sim) return;
      handle(this.args);
      ret.replace(1);
    },
  });
}

serialCall('PurgeComm', args => {
  const flags = args[1].toUInt32();
  if (flags & PURGE_RXCLEAR) rx = [];
  send({ ev: 'purge', flags });
});

serialCall('GetCommState', args => {
  const p = args[1];
  p.writeU32(28);
  p.add(4).writeU32(dcb.baud);
  p.add(8).writeU32(dcb.flags);
  p.add(18).writeU8(dcb.byteSize);
  p.add(19).writeU8(dcb.parity);
  p.add(20).writeU8(dcb.stopBits);
});

serialCall('SetCommState', args => {
  const p = args[1];
  dcb = { baud: p.add(4).readU32(), flags: p.add(8).readU32(), byteSize: p.add(18).readU8(),
          parity: p.add(19).readU8(), stopBits: p.add(20).readU8() };
  send({ ev: 'dcb', baud: dcb.baud, flags: '0x' + dcb.flags.toString(16), byteSize: dcb.byteSize,
         parity: dcb.parity, stopBits: dcb.stopBits });
});

serialCall('GetCommTimeouts', args => {
  timeouts.forEach((v, i) => args[1].add(4 * i).writeU32(v));
});

serialCall('SetCommTimeouts', args => {
  timeouts = [0, 1, 2, 3, 4].map(i => args[1].add(4 * i).readU32());
  send({ ev: 'timeouts', readInterval: timeouts[0], readTotalMul: timeouts[1], readTotalConst: timeouts[2],
         writeTotalMul: timeouts[3], writeTotalConst: timeouts[4] });
});

rpc.exports = {
  configure(c) {
    cfg = c;
    cfg.port = String(c.port).toUpperCase();
    rx = [];
    return true;
  },
};

send({ ev: 'ready', arch: Process.arch, pid: Process.id });

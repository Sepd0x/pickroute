// A .zip made by hand for the tests (files stored, no compression), as the server reads it: each file's header, the central
// directory and the end record. <size>: the whole .zip that many bytes, the first file's data padded to it (22 is an empty .zip).
import { crc32 } from 'node:zlib';

/** files: [[name, data (text or bytes)], ...]. <over>: change the end record's numbers or a file's local name, to make bad ones. */
export function makeZip(files, size = null, over = {}) {
  if (size === 22) files = [];
  const list = files.map(([n, d]) => [Buffer.from(n, 'latin1'), Buffer.from(d)]);
  if (size != null && list.length) {
    const fixed = list.reduce((s, [n, d], i) => s + 30 + n.length + 46 + n.length + (i ? d.length : 0), 22);
    if (size < fixed) throw new Error(`a .zip of these files has at least ${fixed} bytes`);
    list[0][1] = Buffer.alloc(size - fixed, 'x');
  }
  const local = [], central = [];
  let off = 0;
  for (const [i, [name, data]] of list.entries()) {
    const c = crc32(data);
    const own = over.localName && i === 0 ? Buffer.from(over.localName, 'latin1') : name;
    const h = Buffer.alloc(30);
    h.writeUInt32LE(0x04034b50, 0); h.writeUInt16LE(20, 4); h.writeUInt32LE(c, 14); h.writeUInt32LE(data.length, 18); h.writeUInt32LE(data.length, 22); h.writeUInt16LE(own.length, 26);
    local.push(h, own, data);
    const e = Buffer.alloc(46);
    e.writeUInt32LE(0x02014b50, 0); e.writeUInt16LE(20, 4); e.writeUInt16LE(20, 6); e.writeUInt32LE(c, 16); e.writeUInt32LE(data.length, 20); e.writeUInt32LE(data.length, 24);
    e.writeUInt16LE(name.length, 28); e.writeUInt32LE(off, 42);
    central.push(e, name);
    off += 30 + own.length + data.length;
  }
  const cd = Buffer.concat(central);
  const end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50, 0);
  end.writeUInt16LE(over.count ?? list.length, 8); end.writeUInt16LE(over.count ?? list.length, 10);
  end.writeUInt32LE(cd.length, 12); end.writeUInt32LE(over.start ?? off, 16);
  return Buffer.concat([...local, cd, end]);
}

/** The files Save bug report puts in a .zip (src/Core/Report.cs Build), the ones that are there when a file can't be read too. */
export const APP_FILES = ['now.txt', 'settings.json', 'app/registo.log', 'app/registo.log.old', 'app/crash.txt', 'app/servers.json', 'app/owned.json',
  'app/registo.log.error.txt', 'steam/logs-left-out.txt', 'steam/connection_log.txt', 'steam/connection_log_27015.txt', 'steam/connection_log_27015.txt.error.txt',
  'cs2/console.log', 'cs2/console.log.error.txt'];

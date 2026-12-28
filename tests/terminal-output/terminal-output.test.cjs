'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const { Terminal } = require('../../src/sutty.UI/Assets/Terminal/xterm-6.0.0.js');
const OutputCapture = require('../../src/sutty.UI/Assets/Terminal/sutty-output-capture.js');

function fixture(columns = 40, scrollback = 100) {
  const terminal = new Terminal({ cols: columns, rows: 5, scrollback, allowProposedApi: true });
  const capture = new OutputCapture(terminal);
  const write = data => new Promise(resolve => terminal.write(data, resolve));
  return { terminal, capture, write };
}

test('explicit transcript isolates tabs, renders Unicode and discards on request', async () => {
  const first = fixture(20, 3);
  const other = fixture();
  await first.write('previous> ');
  assert.equal(first.capture.startRecording(), true);
  await other.write('unrelated');
  await first.write('\x1b[31m한글😀\x1b[0m\r\n');
  await first.write('1234'.repeat(100) + '\r\nlast');
  assert.equal(first.capture.stopRecording(), '한글😀\r\n' + '1234'.repeat(100) + '\r\nlast');
  await first.write('later');
  assert.equal(other.capture.stopRecording(), '');
  first.capture.discardRecording();
  assert.equal(first.capture.stopRecording(), '');
  first.terminal.dispose();
  other.terminal.dispose();
});

test('recording goes on after the screen is cleared', async () => {
  for (const clear of ['\x1b[H\x1b[2J\x1b[3J', '\x1b[H\x1b[J', '\x1b[M']) {
    const f = fixture();
    await f.write('$ ');
    f.capture.startRecording();
    await f.write('before\r\n$ clear\r\n' + clear + '$ after\r\nlast');
    const text = f.capture.stopRecording();
    assert.match(text, /before\r\n/);
    assert.match(text, /after\r\nlast$/, JSON.stringify(clear));
    f.terminal.dispose();
  }
});

test('a taller ConPTY screen keeps the rows its shell knows', async () => {
  const f = fixture();
  await f.write(Array.from({ length: 12 }, (_, index) => `line${index}`).join('\r\n') + '\r\n> ');
  // As sutty-terminal.js sets it for a local shell.
  f.terminal.options.windowsPty = { backend: 'conpty', buildNumber: 26100 };
  f.terminal.resize(40, 8);
  const buffer = f.terminal.buffer.active;
  assert.equal(buffer.cursorY, 4, 'the prompt stays on the row ConPTY has it on');
  assert.equal(buffer.getLine(buffer.baseY).translateToString(true), 'line8');
  f.terminal.dispose();
});

test('recording stops at the memory limit without splitting a surrogate pair', async () => {
  const f = fixture(80, 10);
  let stopped = 0;
  f.capture.onRecordingFull = () => { stopped++; };
  f.capture.startRecording();
  // Place the buffer just below its limit and drive the final row through xterm.
  const prefix = 'a'.repeat(1024 * 1024 - 1);
  f.capture.recording.parts.push(prefix);
  f.capture.recording.length = prefix.length;
  await f.write('😀\r\nlater');
  assert.equal(stopped, 1);
  assert.equal(f.capture.stopRecording(), prefix);
  f.terminal.dispose();
});

test('screen copy masks invisible cells by display width, including wraps and scrolled rows', async () => {
  const f = fixture(20);
  f.capture.startRecording();
  await f.write(' a \x1b[8m한글Ａe\u0301😀\x1b[28m b  ');
  assert.equal(f.capture.stopRecording(), ' a 한글Ａe\u0301😀 b  ');
  const line = f.terminal.buffer.active.getLine(0);
  const end = Array.from({ length: line.length }, (_, i) => line.getCell(i).getChars()).indexOf('b');
  const expected = ' a' + ' '.repeat(end - 2) + 'b';
  assert.equal(f.capture.visibleText(), expected);
  await f.write('\r\n123456789012345678\x1b[8m한숨\x1b[28m끝');
  assert.equal(f.capture.visibleText(), expected + '\r\n123456789012345678\r\n  끝');
  await f.write('\r\n4\r\n5\r\n6');
  f.terminal.scrollToTop();
  assert.equal(f.capture.visibleText(), expected + '\r\n123456789012345678\r\n  끝\r\n4\r\n5');
  f.terminal.dispose();
});

test('the visible screen keeps prompts, commands, indentation, blank rows and wide characters', async () => {
  const f = fixture();
  await f.write('user@server:~$ ls\r\n  \x1b[31m한글 😀\x1b[0m\r\n\r\na\tb\r\nuser@server:~$ ');
  assert.equal(f.capture.visibleText(),
    'user@server:~$ ls\r\n  한글 😀\r\n\r\na       b\r\nuser@server:~$');
  f.terminal.dispose();
});

test('the same screen gives the same text however its bytes and blanks arrived', async () => {
  const wire = Buffer.from('$ echo one\r\none\r\n$ echo 둘\r\n둘\r\n$ ');
  const expected = '$ echo one\r\none\r\n$ echo 둘\r\n둘\r\n$';
  for (const size of [1, 3, 7, wire.length]) {
    const f = fixture();
    for (let offset = 0; offset < wire.length; offset += size) {
      await f.write(new Uint8Array(wire.subarray(offset, offset + size)));
    }
    assert.equal(f.capture.visibleText(), expected, `${size}-byte reads`);
    f.terminal.dispose();
  }
  // Full-screen programs often pad rows with written spaces. They look the same.
  const padded = fixture();
  await padded.write('\x1b[Htop' + ' '.repeat(37) + '\x1b[2;1Hcpu' + ' '.repeat(10));
  assert.equal(padded.capture.visibleText(), 'top\r\ncpu');
  padded.terminal.dispose();
});

test('an automatic cursor report does not change what is copied', async () => {
  const f = fixture();
  const replies = [];
  f.terminal.onData(data => replies.push(data));
  await f.write('server$ \x1b[6n');
  await f.write('echo saved\r\nsaved\r\nserver$ ');
  assert.deepEqual(replies, ['\x1b[1;9R']);
  assert.equal(f.capture.visibleText(), 'server$ echo saved\r\nsaved\r\nserver$');
  f.terminal.dispose();
});

test('only rows on show are copied, and scrolling back is respected', async () => {
  const f = fixture(20, 50);
  await f.write(Array.from({ length: 20 }, (_, index) => `line ${index}`).join('\r\n'));
  assert.equal(f.capture.visibleText(), 'line 15\r\nline 16\r\nline 17\r\nline 18\r\nline 19');
  f.terminal.scrollToLine(3);
  const scrolled = 'line 3\r\nline 4\r\nline 5\r\nline 6\r\nline 7';
  assert.equal(f.capture.visibleText(), scrolled);
  await f.write('\r\nlive output');
  assert.equal(f.capture.visibleText(), scrolled, 'live output does not move the reader');
  assert.equal(f.terminal.buffer.active.viewportY, 3, 'copying keeps the scroll position');
  f.terminal.dispose();
});

test('wrapped rows keep the line layout on screen', async () => {
  const f = fixture(20);
  await f.write('0123456789'.repeat(3));
  assert.equal(f.capture.visibleText(), '01234567890123456789\r\n0123456789');
  f.terminal.dispose();
});

test('a full-screen program copies its own screen even after earlier output', async () => {
  const f = fixture();
  await f.write('server$ echo earlier\r\nearlier\r\nserver$ ');
  await f.write('\x1b[?1049h\x1b[Hvim\x1b[5;1H-- INSERT --');
  assert.equal(f.capture.visibleText(), 'vim\r\n\r\n\r\n\r\n-- INSERT --');
  await f.write('\x1b[?1049l');
  assert.equal(f.capture.visibleText(), 'server$ echo earlier\r\nearlier\r\nserver$');
  f.terminal.dispose();
});

test('a blank screen has nothing to copy, a bare prompt does, and terminals stay separate', async () => {
  const f = fixture();
  const other = fixture();
  assert.equal(f.capture.visibleText(), '');
  await f.write('   \r\n \t \r\n');
  assert.equal(f.capture.visibleText(), '');
  await other.write('other session');
  await f.write('\x1b[H\x1b[2JPS C:\\> ');
  assert.equal(f.capture.visibleText(), 'PS C:\\>');
  f.terminal.reset();
  assert.equal(f.capture.visibleText(), '');
  assert.equal(other.capture.visibleText(), 'other session');
  f.terminal.dispose();
  other.terminal.dispose();
});

test('clipboard bridge chunks never split surrogate pairs or lose large output', () => {
  const output = 'x'.repeat(256 * 1024 - 1) + '😀한글' + 'y'.repeat(5 * 1024 * 1024) + '\r\n\r\n';
  const chunks = [...OutputCapture.copyChunks(output)];
  assert.equal(chunks.join(''), output);
  assert.ok(chunks.length > 16);
  for (const chunk of chunks) {
    assert.ok(chunk.length <= 256 * 1024);
    assert.equal(chunk.isWellFormed(), true);
    assert.equal(JSON.parse(JSON.stringify(chunk)), chunk);
  }
});

test('SGR 16-color, 256-color and RGB attributes survive every read boundary and reset per channel', async () => {
  const describe = cell => {
    const channel = (isDefault, isPalette, isRgb, value) => isDefault ? 'default'
      : isPalette ? `palette ${value}` : isRgb ? `rgb ${value.toString(16).padStart(6, '0')}` : 'unknown';
    return channel(cell.isFgDefault(), cell.isFgPalette(), cell.isFgRGB(), cell.getFgColor()) + ' on ' +
      channel(cell.isBgDefault(), cell.isBgPalette(), cell.isBgRGB(), cell.getBgColor());
  };
  // One cell per code: 30-37, 90-97, 40-47 and 100-107, then the issue's three samples.
  const sixteen = [30, 90, 40, 100].map(base => Array.from({ length: 8 }, (_, index) =>
    `\x1b[${base + index}mx\x1b[0m`).join('')).join('');
  const stream = Buffer.from(sixteen + '\r\n' +
    '\x1b[92;44m16 colors\x1b[0m plain\r\n' +
    '\x1b[38;5;208;48;5;17m256 colors\x1b[0m plain\r\n' +
    '\x1b[38;2;12;200;156;48;2;42;32;66mRGB\x1b[39m fg reset\x1b[49m plain\r\n' +
    'no color codes\r\n$ ');
  const render = async chunk => {
    const terminal = new Terminal({ cols: 40, rows: 8, scrollback: 0 });
    for (let offset = 0; offset < stream.length; offset += chunk) {
      await new Promise(resolve => terminal.write(new Uint8Array(stream.subarray(offset, offset + chunk)), resolve));
    }
    const rows = [];
    for (let y = 0; y < 6; y += 1) {
      const line = terminal.buffer.active.getLine(y);
      const runs = [];
      for (let x = 0; x < terminal.cols; x += 1) {
        const cell = line.getCell(x);
        if (!cell.getChars()) break;
        const style = describe(cell);
        if (runs.length && runs.at(-1).style === style) runs.at(-1).text += cell.getChars();
        else runs.push({ text: cell.getChars(), style });
      }
      rows.push(runs.map(run => `${run.text}=${run.style}`));
    }
    terminal.dispose();
    return rows;
  };

  const whole = await render(stream.length);
  assert.deepEqual(whole[0], [
    ...Array.from({ length: 8 }, (_, index) => `x=palette ${index} on default`),
    ...Array.from({ length: 8 }, (_, index) => `x=palette ${index + 8} on default`),
    ...Array.from({ length: 8 }, (_, index) => `x=default on palette ${index}`),
    ...Array.from({ length: 8 }, (_, index) => `x=default on palette ${index + 8}`)
  ]);
  assert.deepEqual(whole.slice(1), [
    ['16 colors=palette 10 on palette 4', ' plain=default on default'],
    ['256 colors=palette 208 on palette 17', ' plain=default on default'],
    ['RGB=rgb 0cc89c on rgb 2a2042', ' fg reset=default on rgb 2a2042', ' plain=default on default'],
    ['no color codes=default on default'],
    ['$ =default on default']
  ]);
  // TCP and SSH channel reads can end inside any escape sequence or parameter.
  for (const chunk of [1, 2, 3, 5, 7, 11]) {
    assert.deepEqual(await render(chunk), whole, `${chunk}-byte reads`);
  }
});

test('OSC titles carry a bounded directory separately from the short title', async () => {
  const titleMessage = require('../../src/sutty.UI/Assets/Terminal/sutty-terminal.js');
  const terminal = new Terminal();
  const messages = [];
  terminal.onTitleChange(title => messages.push(JSON.parse(JSON.stringify(titleMessage(title)))));
  async function send(title, code = 2) {
    await new Promise(resolve => terminal.write('\x1b]' + code + ';' + title + '\x07', resolve));
    return messages.shift();
  }
  try {
    for (const length of [255, 256, 257, 320, 4096]) {
      const tail = '/배포/😀/current';
      const path = '/' + 'a'.repeat(length - tail.length - 1) + tail;
      const message = await send(path);
      assert.equal(message.directory, path);
      assert.equal(message.text.length, Math.min(length, 256));
    }
    for (const prefix of ['deploy@web-01: ', 'deploy@web-01:', 'root@[2001:db8::1]: ']) {
      const message = await send(prefix + '~/app', 0);
      assert.equal(message.directory, '~/app');
      assert.equal(message.host, prefix.startsWith('root') ? '[2001:db8::1]' : 'web-01');
    }
    for (const title of ['https://example.com', 'vim: /etc/hosts', 'htop', 'tmux', 'host:/tmp',
      'user@host://example.com', '//example.com', '~unknown', '']) {
      const message = await send(title);
      assert.equal(message.directory, '');
      assert.equal(message.host, '');
    }
    assert.equal((await send('/a\u200bb')).directory, '/ab');
    assert.equal((await send('/work')).host, '');
    const path = '/' + 'x'.repeat(254) + '😀' + 'a'.repeat(4094);
    const message = await send(path);
    assert.equal(message.text, path.slice(0, 255));
    assert.equal(message.directory, '…' + 'a'.repeat(4094));
  } finally {
    terminal.dispose();
  }
});

// #202: Alt+Tab and the taskbar show the window title, which must not follow a session.
test('the main window title is fixed and no app code changes it', () => {
  const root = path.join(__dirname, '../../src/sutty.UI');
  const xaml = fs.readFileSync(path.join(root, 'Views/MainWindow.xaml'), 'utf8');
  assert.match(xaml.slice(0, xaml.indexOf('>', xaml.indexOf('<Window'))), /\sTitle="sutty"\s/);
  const sources = fs.readdirSync(root, { recursive: true })
    .filter(file => file.endsWith('.cs') && !/^(bin|obj)[\\/]/.test(file));
  assert.ok(sources.length > 50);
  for (const file of sources) {
    const text = fs.readFileSync(path.join(root, file), 'utf8');
    assert.doesNotMatch(text, /\bSetWindowText|\b(?:this|\w*[wW]indow)\.Title\s*=[^=]/, file);
    if (/[\\/]MainWindow[^\\/]*\.cs$/.test(file))
      assert.doesNotMatch(text, /^\s*Title\s*=.*;\s*$/m, file);
  }
});

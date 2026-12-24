'use strict';

const assert = require('node:assert/strict');
const { test } = require('node:test');
const { Terminal } = require('../../src/sutty.UI/Assets/Terminal/xterm-6.0.0.js');
const OutputCapture = require('../../src/sutty.UI/Assets/Terminal/sutty-output-capture.js');
const marker = value => `\x1b]133;${value}\x07`;

function fixture(columns = 40, scrollback = 100) {
  const terminal = new Terminal({ cols: columns, rows: 5, scrollback });
  const capture = new OutputCapture(terminal);
  const write = data => new Promise(resolve => terminal.write(data, () => {
    capture.parsed();
    resolve();
  }));
  const prompt = async (text = 'PS C:\\> ') => {
    await write(marker('A') + text + marker('B'));
  };
  const command = async (text = 'command') => {
    capture.input(text);
    await write(text);
    capture.input('\r');
    await write('\r\n');
  };
  return { terminal, capture, write, prompt, command };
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

test('combined output preserves indentation, explicit trailing spaces and final blank lines', async () => {
  const f = fixture();
  await f.prompt();
  await f.command();
  await f.write('  stdout  \r\n\x1b[31mstderr\x1b[0m\r\n\r\n');
  await f.prompt();
  assert.equal(f.capture.snapshot(), '  stdout  \r\nstderr\r\n\r\n');
  f.terminal.dispose();
});

test('split UTF-8 and shell markers do not become packet-sized output', async () => {
  const f = fixture();
  await f.prompt();
  await f.command();
  const wire = Buffer.from('한글 😀\r\nsecond\r\n' + marker('A') + 'PS C:\\> ' + marker('B'));
  for (let index = 0; index < wire.length; index += 1) {
    await f.write(new Uint8Array(wire.subarray(index, index + 1)));
  }
  assert.equal(f.capture.snapshot(), '한글 😀\r\nsecond\r\n');
  f.terminal.dispose();
});

test('a command that prints nothing keeps the last output, excluding both echo and prompt', async () => {
  const f = fixture();
  await f.prompt('C:\\>');
  await f.command('echo old');
  await f.write('old\r\n');
  await f.prompt('C:\\>');
  assert.equal(f.capture.snapshot(), 'old\r\n');
  await f.command('cd .');
  assert.equal(f.capture.snapshot(), 'old\r\n', 'while the silent command runs');
  await f.prompt('C:\\>');
  assert.equal(f.capture.snapshot(), 'old\r\n');
  await f.command('echo new');
  await f.write('new\r\n');
  await f.prompt('C:\\>');
  assert.equal(f.capture.snapshot(), 'new\r\n');
  f.terminal.dispose();
});

test('soft wraps concatenate while hard newlines and whitespace-only lines survive', async () => {
  const f = fixture(20);
  await f.prompt();
  await f.command();
  const output = '0123456789'.repeat(6) + '  \r\n   \r\n';
  await f.write(output);
  await f.prompt();
  assert.equal(f.capture.snapshot(), output);
  f.terminal.dispose();
});

test('output before scrollback eviction remains part of the last command', async () => {
  const f = fixture(20, 3);
  await f.prompt();
  await f.command();
  const output = Array.from({ length: 80 }, (_, index) => `line ${index}\r\n`).join('');
  await f.write(output);
  await f.prompt();
  assert.equal(f.capture.snapshot(), output);
  f.terminal.dispose();
});

test('one long soft-wrapped output survives scrollback eviction without added newlines', async () => {
  const f = fixture(20, 3);
  await f.prompt();
  await f.command();
  const output = '0123456789'.repeat(150) + '\r\n';
  await f.write(output);
  await f.prompt();
  assert.equal(f.capture.snapshot(), output);
  f.terminal.dispose();
});

test('ConPTY cursor addressing preserves leading blank output and excludes wrapped command echo', async () => {
  const f = fixture(20);
  f.terminal.resize(20, 12);
  f.capture.shell = 'cmd';
  await f.prompt('C:\\>');
  f.capture.input('echo(&echo(  stdout  &echo(  stderr  &echo(\r');
  await f.write('echo(&echo(  stdout  &echo(  stderr  &echo(\x1b[5;1H  stdout  \r\n  stderr  \x1b[9;1H');
  await f.prompt('C:\\>');
  assert.equal(f.capture.snapshot(), '\r\n  stdout  \r\n  stderr  \r\n\r\n');
  f.terminal.dispose();
});

test('CMD removes exactly its own separator and retains command blank lines', async () => {
  const f = fixture();
  f.capture.shell = 'cmd';
  await f.prompt('C:\\>');
  await f.command('cd .');
  await f.write('\r\n');
  await f.prompt('C:\\>');
  assert.equal(f.capture.snapshot(), '');
  await f.command('echo(&echo x&echo(');
  await f.write('\r\nx\r\n\r\n\r\n');
  await f.prompt('C:\\>');
  assert.equal(f.capture.snapshot(), '\r\nx\r\n\r\n');
  await f.command('echo(');
  await f.write('\r\n\r\n');
  await f.prompt('C:\\>');
  assert.equal(f.capture.snapshot(), '\r\nx\r\n\r\n', 'blank lines alone are nothing to paste');
  f.terminal.dispose();
});

test('copy during execution returns all output so far and handles carriage-return repaint', async () => {
  const f = fixture();
  await f.prompt();
  await f.command();
  await f.write('first\r\n0%\r100%');
  assert.equal(f.capture.snapshot(), 'first\r\n100%');
  await f.write('\r\n');
  await f.prompt();
  assert.equal(f.capture.snapshot(), 'first\r\n100%\r\n');
  f.terminal.dispose();
});

test('OSC C/D boundaries support no input echo and unterminated output', async () => {
  const f = fixture();
  await f.prompt();
  await f.write('\r\n' + marker('C') + '  no newline  ' + marker('D;0'));
  await f.prompt();
  assert.equal(f.capture.snapshot(), '  no newline  ');
  f.terminal.dispose();
});

test('typing the next command does not replace the previous output', async () => {
  const f = fixture();
  await f.prompt();
  await f.command();
  await f.write('result\r\n');
  await f.prompt();
  f.capture.input('next');
  await f.write('next');
  assert.equal(f.capture.snapshot(), 'result\r\n');
  f.terminal.dispose();
});

test('ordinary remote prompts delimit output without modifying the remote shell', async () => {
  const f = fixture();
  await f.write('user@server:~$ ');
  await f.command('ls');
  await f.write('a.txt\r\n  b.txt  \r\nuser@server:~$ ');
  assert.equal(f.capture.snapshot(), 'a.txt\r\n  b.txt  \r\n');
  f.terminal.dispose();
});

test('markerless SSH nested inside integrated CMD captures the latest remote command', async () => {
  const f = fixture();
  f.capture.shell = 'cmd';
  await f.prompt('C:\\>');
  await f.command('ssh server');
  await f.write('Welcome\r\nuser@server:~$ ');
  assert.equal(f.capture.snapshot(), 'Welcome\r\n');
  await f.command('echo hello');
  await f.write('hello\r\nuser@server:~$ ');
  assert.equal(f.capture.snapshot(), 'hello\r\n');
  await f.command('true');
  await f.write('user@server:~$ ');
  await f.command('');
  await f.write('user@server:~$ ');
  assert.equal(f.capture.snapshot(), 'hello\r\n');
  await f.command('exit');
  await f.write('logout\r\n\r\n');
  await f.prompt('C:\\>');
  await f.command('cd .');
  await f.write('\r\n');
  await f.prompt('C:\\>');
  assert.equal(f.capture.snapshot(), 'logout\r\n');
  f.terminal.dispose();
});

test('native command input is tracked through prompt and echo boundaries', async () => {
  const f = fixture();
  await f.prompt();
  await f.write('echo result\r\nresult\r\n');
  await f.prompt();
  assert.equal(f.capture.snapshot(), 'result\r\n');
  f.terminal.dispose();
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

test('terminal reset clears all captures and integration state', async () => {
  const f = fixture();
  await f.prompt();
  await f.command();
  await f.write('secret\r\n');
  await f.prompt();
  f.capture.reset();
  f.terminal.reset();
  assert.equal(f.capture.snapshot(), '');
  f.terminal.dispose();
});

test('an unmarked remote shell tracks saved commands and every line of a multi-line paste', async () => {
  const f = fixture();
  await f.write('Welcome\r\nuser@server:~$ ');
  assert.equal(f.capture.snapshot(), '', 'a login banner is not command output');
  await f.write('echo saved\r\n');
  await f.write('saved\r\nuser@server:~$ ');
  assert.equal(f.capture.snapshot(), 'saved\r\n');
  f.capture.input('echo one\recho two\r');
  await f.write('echo one\r\none\r\nuser@server:~$ ');
  await f.write('echo two\r\ntwo\r\nuser@server:~$ ');
  assert.equal(f.capture.snapshot(), 'two\r\n');
  f.terminal.dispose();
});

test('a completion list at an unmarked prompt is not command output', async () => {
  const f = fixture();
  await f.write('user@server:~$ ');
  await f.command('echo kept');
  await f.write('kept\r\nuser@server:~$ ');
  f.capture.input('\x1b[A');
  await f.write('cat a');
  f.capture.input('\t');
  await f.write('\r\na.txt  ab.txt\r\nuser@server:~$ cat a');
  assert.equal(f.capture.snapshot(), 'kept\r\n');
  f.capture.input('b.txt');
  await f.write('b.txt');
  f.capture.input('\r');
  await f.write('\r\nfile\r\nuser@server:~$ ');
  assert.equal(f.capture.snapshot(), 'file\r\n');
  f.terminal.dispose();
});

test('a full-screen program copies its screen only when the session has no earlier output', async () => {
  const f = fixture();
  await f.write('\x1b[?1049h\x1b[Htmux$ ls\r\na.txt');
  assert.equal(f.capture.snapshot(), 'tmux$ ls\r\na.txt');
  await f.write('\x1b[?1049l');
  assert.equal(f.capture.snapshot(), '');
  await f.write('user@server:~$ ');
  await f.command('echo kept');
  await f.write('kept\r\nuser@server:~$ ');
  await f.write('\x1b[?1049h\x1b[Hvim');
  assert.equal(f.capture.snapshot(), 'kept\r\n');
  f.terminal.dispose();
});

test('a session whose commands print nothing still has nothing to copy', async () => {
  const f = fixture();
  await f.prompt();
  assert.equal(f.capture.snapshot(), '');
  await f.command('no-output');
  await f.prompt();
  assert.equal(f.capture.snapshot(), '');
  f.terminal.dispose();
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

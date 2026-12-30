'use strict';

// DRAFT for #300. Runs the suggestion engine against the packaged xterm.js, without a browser:
//   node --test tests/terminal-output/autosuggest.test.cjs

const assert = require('node:assert/strict');
const { test } = require('node:test');
const { Terminal } = require('../../src/sutty.UI/Assets/Terminal/xterm-6.0.0.js');
const Autosuggest = require('../../src/sutty.UI/Assets/Terminal/sutty-autosuggest.js');

const nonce = '0123456789abcdef0123456789abcdef';
const sessionPrompt = '\x1b]777;sutty-cmd;' + nonce + ';0\x07\x1b]133;A\x07$ \x1b]133;B\x07';
const backTab = { key: 'Tab', shiftKey: true, ctrlKey: false, altKey: false, metaKey: false, repeat: false };

function fixture(config, columns = 60) {
  const terminal = new Terminal({ cols: columns, rows: 6, scrollback: 50, allowProposedApi: true });
  const f = { terminal, sent: [], learned: [], ghosts: [], clock: 1000 };
  f.engine = new Autosuggest(terminal, {
    send: text => f.sent.push(text),
    learn: text => f.learned.push(text),
    render: ghost => f.ghosts.push(ghost),
    now: () => f.clock
  });
  f.write = data => new Promise(resolve => terminal.write(data, resolve));
  // A key the shell echoes, as a tty or a line editor does.
  f.type = async (text, echo = true) => {
    for (const character of text) {
      f.engine.input(character, 'typed');
      if (echo) await f.write(character);
    }
  };
  f.ghost = () => f.engine.ghost && f.engine.ghost.text;
  f.engine.configure(Object.assign({ level: 1, shell: 'linux', echo: true }, config));
  return f;
}

test('built-in lists are printable, unique, and every entry can be reached', () => {
  for (const [shell, list] of Object.entries(Autosuggest.seeds)) {
    assert.equal(new Set(list).size, list.length, shell + ' has a duplicate');
    const keys = shell === 'powershell' || shell === 'cmd' ? list.map(item => item.toLowerCase()) : list;
    list.forEach((item, index) => {
      assert.match(item, /^[\x20-\x7e]{3,200}$/, shell + ': ' + JSON.stringify(item));
      assert.equal(item, item.trimStart());
      let reachable = false;
      for (let length = 2; length < item.length && !reachable; length++) {
        const prefix = keys[index].slice(0, length);
        reachable = keys.findIndex(key => key.length > prefix.length && key.startsWith(prefix)) === index;
      }
      assert.ok(reachable, shell + ': never shown: ' + item);
    });
  }
});

test('echoed keys show the rest of a built-in command, and Shift+Tab types only that rest', async () => {
  const f = fixture();
  await f.write('[user@host ~]$ ');
  await f.type('d');
  assert.equal(f.ghost(), null, 'one character is not enough');
  await f.type('f');
  assert.equal(f.ghost(), ' -h');
  assert.equal(f.engine.ghost.x, 17);
  assert.equal(f.engine.key(backTab), true);
  assert.deepEqual(f.sent, [' -h']);
  assert.ok(!/[\t\r\n\x1b]/.test(f.sent.join('')), 'no Tab, Enter or escape is ever sent');
  await f.write(' -h');
  assert.equal(f.ghost(), null, 'a complete command has nothing more to offer');
  // The terminal holds only what the shell printed.
  assert.equal(f.terminal.buffer.active.getLine(0).translateToString(true), '[user@host ~]$ df -h');
});

test('typing along a suggestion keeps it in place without redrawing it from nothing', async () => {
  const f = fixture();
  await f.write('$ ');
  await f.type('ku');
  assert.equal(f.ghost(), 'bectl get pods -A');
  const before = f.ghosts.length;
  f.engine.input('b', 'typed');
  assert.equal(f.ghost(), 'ectl get pods -A', 'shrinks before the echo arrives');
  assert.equal(f.engine.ghost.x, 5);
  await f.write('b');
  assert.equal(f.ghosts.length, before + 1, 'the echo changes nothing on screen');
  assert.ok(f.ghosts.slice(before).every(Boolean), 'never hidden in between');
  f.engine.input('x', 'typed');
  assert.equal(f.ghost(), null, 'another character hides it at once');
});

test('Enter never accepts: the command runs as typed', async () => {
  const f = fixture();
  await f.write('$ ');
  await f.type('df');
  f.engine.input('\r', 'typed');
  assert.equal(f.ghost(), null);
  assert.deepEqual(f.sent, []);
});

test('no echo (a password), no suggestion', async () => {
  const f = fixture();
  await f.write('Password: ');
  await f.type('df -h', false);
  await f.write('');
  assert.equal(f.ghost(), null);
  assert.deepEqual(f.ghosts, []);
});

test('output that is not the echo ends the line until the next Enter', async () => {
  const f = fixture();
  await f.write('$ ');
  f.engine.input('d', 'typed');
  await f.write('\r\nbackground job done\r\n$ d');
  await f.type('f');
  assert.equal(f.ghost(), null);
  f.engine.input('\r', 'typed');
  await f.write('\r\n$ ');
  await f.type('df');
  assert.equal(f.ghost(), ' -h');
});

test('Tab goes to the shell, and the line it completes is left alone', async () => {
  const f = fixture();
  await f.write('$ ');
  await f.type('df');
  assert.equal(f.engine.key({ key: 'Tab', shiftKey: false }), false, 'plain Tab is never taken');
  f.engine.input('\t', 'typed');
  assert.equal(f.ghost(), null);
  await f.write('isk-report ');
  await f.type('-h');
  assert.equal(f.ghost(), null);
  assert.equal(f.engine.key(backTab), false, 'the shell owns this line now, with its own Shift+Tab');
});

test('full-screen programs and pastes are left alone', async () => {
  const f = fixture();
  await f.write('$ ');
  await f.write('\x1b[?1049h');
  await f.type('df');
  assert.equal(f.ghost(), null);
  assert.equal(f.engine.key(backTab), false);
  await f.write('\x1b[?1049l');
  f.engine.input('\r', 'typed');
  await f.write('\r\n$ ');
  f.engine.input('df', 'paste');
  await f.write('df');
  assert.equal(f.ghost(), null);
});

test('a suggestion is shown only whole, and only over empty cells', async () => {
  const narrow = fixture({}, 30);
  await narrow.write('[user@some-long-host ~]$ ');
  await narrow.type('ku');
  assert.equal(narrow.ghost(), null, 'does not fit');

  const f = fixture();
  await f.write('$ ');
  // A shell's own suggestion, drawn after the cursor.
  f.engine.input('d', 'typed');
  await f.write('d');
  f.engine.input('f', 'typed');
  await f.write('f\x1b[2m -hT\x1b[0m\x1b[4D');
  assert.equal(f.ghost(), null);
});

test('Shift+Tab on a typed line without a suggestion is taken, and does nothing', async () => {
  const f = fixture({ shell: 'aix' });
  await f.write('$ ');
  assert.equal(f.engine.key(backTab), false, 'an empty line is not touched');
  await f.type('zz');
  assert.equal(f.ghost(), null);
  assert.equal(f.engine.key(backTab), true, 'no Esc [ Z reaches a ksh line');
  assert.deepEqual(f.sent, []);
  f.engine.input('\x7f', 'typed');
  await f.write('\b \b');
  f.engine.input('\x7f', 'typed');
  await f.write('\b \b');
  await f.type('df');
  assert.equal(f.ghost(), ' -g', 'AIX gets its own list');

  // Everywhere else the key is the shell's own whenever there is nothing to accept.
  const linux = fixture();
  await linux.write('$ ');
  await linux.type('dfx');
  assert.equal(linux.ghost(), null);
  assert.equal(linux.engine.key(backTab), false);
});

test('a held Shift+Tab accepts once', async () => {
  const f = fixture();
  await f.write('$ ');
  await f.type('do');
  assert.equal(f.ghost(), 'cker ps');
  assert.equal(f.engine.key(backTab), true);
  await f.write('cker ps');
  assert.equal(f.ghost(), ' -a');
  assert.equal(f.engine.key(Object.assign({}, backTab, { repeat: true })), true);
  assert.deepEqual(f.sent, ['cker ps']);
});

test('Shift+Tab before the last echo does nothing, then and later', async () => {
  const f = fixture();
  await f.write('$ ');
  await f.type('df');
  f.engine.input(' ', 'typed');
  assert.equal(f.ghost(), '-h');
  assert.equal(f.engine.key(backTab), true, 'not sent to the shell either');
  assert.deepEqual(f.sent, [], 'not while a key is still on its way');
  await f.write(' ');
  assert.deepEqual(f.sent, [], 'and the press is not kept for when the echo arrives');
  assert.equal(f.engine.key(backTab), true);
  assert.deepEqual(f.sent, ['-h'], 'a press on the verified line accepts');
});

test('without permission to trust echoes, only a marked prompt is used', async () => {
  const f = fixture({ shell: 'powershell', echo: false });
  await f.write('PS C:\\> ');
  await f.type('get-ch');
  assert.equal(f.ghost(), null);
  f.engine.input('\r', 'typed');
  await f.write('\r\n\x1b]133;A\x07PS C:\\> \x1b]133;B\x07');
  await f.type('get-ch');
  assert.equal(f.ghost(), 'ildItem', 'PowerShell names match in any case');
  f.engine.key(backTab);
  assert.deepEqual(f.sent, ['ildItem']);
});

test('at a marked prompt the line the shell recalls is read from the screen', async () => {
  const f = fixture({ echo: false });
  await f.write('\x1b]133;B\x07$ ');
  // The marker can arrive before the prompt text (ConPTY). The first key sets the start.
  f.engine.input('\x1b[A', 'typed');
  await f.write('docker');
  assert.equal(f.ghost(), ' ps');
  assert.equal(f.engine.key(backTab), true);
  assert.deepEqual(f.sent, [' ps']);
  await f.write(' ps');
  await f.type(' ');
  assert.equal(f.ghost(), '-a');
});

test('keys typed before a marked prompt appeared spoil that one line', async () => {
  const f = fixture({ echo: false });
  await f.write('\x1b]133;B\x07$ ');
  f.engine.input('\r', 'typed');
  await f.write('\r\n');
  f.engine.input('d', 'typed');
  await f.write('\x1b]133;B\x07$ d');
  await f.type('f');
  assert.equal(f.ghost(), null);
});

test('keys typed while a command runs, then redrawn after the prompt, leave no suggestion behind', async () => {
  const f = fixture();
  await f.write('$ ');
  await f.type('sleep 1');
  f.engine.input('\r', 'typed');
  await f.write('\r\n');
  await f.type('upt');
  assert.equal(f.ghost(), 'ime', 'the tty echo alone is a verified line');
  // The shell prints its prompt after the echo and repeats the pending keys.
  await f.write('$ upt');
  assert.equal(f.ghost(), null);
  assert.equal(f.engine.key(backTab), false);
});

test('turning the feature on works at the prompt that is already shown', async () => {
  const f = fixture({ level: 0, shell: 'powershell', echo: false });
  await f.write('\x1b]133;B\x07PS> ');
  f.engine.configure({ level: 1, shell: 'powershell', echo: false });
  await f.type('get-ser');
  assert.equal(f.ghost(), 'vice');

  const typed = fixture({ level: 0, shell: 'powershell', echo: false });
  await typed.write('\x1b]133;B\x07PS> ');
  await typed.type('x');
  typed.engine.configure({ level: 1, shell: 'powershell', echo: false });
  await typed.type('get-ser');
  assert.equal(typed.ghost(), null, 'a line partly typed before is not guessed at');
});

test('level 2 learns a line only when this session reports its success', async () => {
  const run = async (line, status, options = {}) => {
    const f = fixture({ level: 2, shell: 'powershell', echo: false, nonce });
    await f.write(sessionPrompt);
    if (options.paste) {
      f.engine.input(line, 'paste');
      await f.write(line);
    } else await f.type(line);
    f.engine.input('\r', 'typed');
    await f.write('\r\noutput\r\n' + status + '\x1b]133;A\x07PS> \x1b]133;B\x07');
    return f.learned;
  };
  const ok = '\x1b]777;sutty-cmd;' + nonce + ';0\x07';
  assert.deepEqual(await run('Get-Volume', ok), ['Get-Volume']);
  assert.deepEqual(await run('Get-Volume', '\x1b]777;sutty-cmd;' + nonce + ';1\x07'), [], 'failed');
  assert.deepEqual(await run('Get-Volume', ''), [], 'no report');
  assert.deepEqual(await run('Get-Volume', '\x1b]777;sutty-cmd;' + 'f'.repeat(32) + ';0\x07'), [], 'forged');
  assert.deepEqual(await run('Get-Volume', '\x1b]133;D;0\x07'), [], 'the public marker proves nothing');
  assert.deepEqual(await run('Get-Volume', ok, { paste: true }), [], 'pasted');
  assert.deepEqual(await run('Remove-Item C:\\temp\\a.txt', ok), [], 'destructive');
  assert.deepEqual(await run(' Get-Volume', ok), [], 'a leading space asks not to be kept');
});

test('level 1 never learns, and a learned command ranks above the built-in one', async () => {
  const one = fixture({ level: 1, shell: 'linux', echo: false, nonce, items: ['df -hT'] });
  await one.write('\x1b]133;B\x07$ ');
  await one.type('df');
  assert.equal(one.ghost(), ' -h', 'level 1 ignores learned commands');
  one.engine.input('\r', 'typed');
  await one.write('\r\n\x1b]777;sutty-cmd;' + nonce + ';0\x07\x1b]133;B\x07$ ');
  assert.deepEqual(one.learned, []);

  const two = fixture({ level: 2, shell: 'linux', echo: false, nonce, items: ['df -hT', 'bad\titem', 7] });
  await two.write(sessionPrompt);
  await two.type('df');
  assert.equal(two.ghost(), ' -hT');
});

test('learned commands are never offered on a line the shell did not mark', async () => {
  // A program asking for input echoes keys exactly as a shell does.
  const f = fixture({ level: 2, shell: 'linux', echo: true, items: ['df -h /demo'] });
  await f.write('Name: ');
  await f.type('df');
  assert.equal(f.ghost(), ' -h', 'only the built-in entry');
  f.engine.key(backTab);
  assert.deepEqual(f.sent, [' -h']);

  // The same list at a marked prompt.
  const marked = fixture({ level: 2, shell: 'linux', echo: true, nonce, items: ['df -h /demo'] });
  await marked.write(sessionPrompt);
  await marked.type('df');
  assert.equal(marked.ghost(), ' -h /demo');
});

test('a public prompt alone cannot recall or learn personal commands', async () => {
  for (const session of ['', nonce]) {
    const f = fixture({ level: 2, nonce: session, items: ['df -h /demo'] });
    await f.write('$ \x1b]133;B\x07');
    await f.type('df');
    assert.equal(f.ghost(), ' -h', 'built-in only');
    await f.type(' -hT');
    f.engine.input('\r', 'typed');
    await f.write('\r\n' + sessionPrompt);
    assert.deepEqual(f.learned, [], 'later success cannot certify an earlier public prompt');
    await f.write('$ \x1b]133;B\x07');
    await f.type('df');
    assert.equal(f.ghost(), ' -h', 'a report belongs to only one prompt');
  }
});

test('changing the session invalidates the old suggestion and pending command', async () => {
  const f = fixture({ level: 2, nonce, items: ['df -hT'] });
  await f.write(sessionPrompt);
  await f.type('df');
  assert.equal(f.ghost(), ' -hT');
  const next = 'f'.repeat(32);
  f.engine.configure({ level: 2, shell: 'linux', nonce: next });
  assert.equal(f.ghost(), null);
  assert.equal(f.engine.key(backTab), false);
  await f.write('\r\n' + sessionPrompt.replace(nonce, next));
  await f.type('df -hT');
  f.engine.input('\r', 'typed');
  f.engine.configure({ level: 2, shell: 'linux', nonce });
  await f.write('\r\n' + sessionPrompt);
  assert.deepEqual(f.learned, []);
});

test('paste and focus loss invalidate the suggestion even when further output arrives', async () => {
  const f = fixture({ level: 2, nonce, items: ['df -hT'] });
  await f.write(sessionPrompt);
  f.engine.input('df', 'paste');
  await f.write('df');
  assert.equal(f.ghost(), null);
  f.engine.input('\r', 'typed');
  await f.write('\r\n' + sessionPrompt);
  await f.type('df');
  assert.equal(f.ghost(), ' -hT');
  f.engine.pause();
  await f.write('\x1b[0m');
  f.engine.resume();
  assert.equal(f.ghost(), null);
  assert.equal(f.engine.key(backTab), false);
  assert.deepEqual(f.sent, []);
});

test('once a shell marks its prompts, a line without a mark offers nothing', async () => {
  const f = fixture({ level: 2, shell: 'linux', echo: true, nonce, items: ['df -h /demo'] });
  await f.write(sessionPrompt);
  await f.type('./ask');
  f.engine.input('\r', 'typed');
  await f.write('\r\nName: ');
  await f.type('df');
  assert.equal(f.ghost(), null);
  assert.equal(f.engine.key(backTab), false);
  assert.deepEqual(f.sent, []);
  f.engine.input('\r', 'typed');
  // Keys were typed since the last mark, so this prompt counts only with the mark at its end.
  await f.write('\r\n' + sessionPrompt);
  await f.type('df');
  assert.equal(f.ghost(), ' -h /demo', 'the next marked prompt works again');
});

test('a command learned in this session is offered at once, and stored text is checked again', async () => {
  const f = fixture({ level: 2, shell: 'powershell', echo: false, nonce,
    items: ['Remove-Item C:\\temp\\a.txt', 'kubectl -n qa delete pod demo', 'Get-Volume -DriveLetter C'] });
  await f.write(sessionPrompt);
  await f.type('Get-Process -Name sutty');
  f.engine.input('\r', 'typed');
  await f.write('\r\n\x1b]777;sutty-cmd;' + nonce + ';0\x07\x1b]133;B\x07PS> ');
  assert.deepEqual(f.learned, ['Get-Process -Name sutty']);
  await f.type('get-pr');
  assert.equal(f.ghost(), 'ocess -Name sutty', 'no list had to come back from the host');
  for (let index = 0; index < 6; index++) {
    f.engine.input('\x7f', 'typed');
    await f.write('\b \b');
  }
  await f.type('get-vo');
  assert.equal(f.ghost(), 'lume -DriveLetter C');
  for (let index = 0; index < 6; index++) {
    f.engine.input('\x7f', 'typed');
    await f.write('\b \b');
  }
  await f.type('remove-');
  assert.equal(f.ghost(), null, 'stored under an older rule, not offered under this one');
});

test('what may be remembered', () => {
  for (const text of ['df -hT', 'uptime', 'systemctl status nginx', 'kubectl get pods -n web',
    'journalctl --no-pager -u sshd -n 50', 'sudo ss -lntup', 'Get-Service', 'lsvg -o', 'ls -al /var/log',
    'find . -name core', 'ip addr show eth0', 'cd /var/log', 'git status', 'docker logs --tail 100 web',
    'hostname', 'crontab -l']) {
    assert.equal(Autosuggest.isLearnable(text), true, text);
  }
  for (const text of ['rm -rf /tmp/x', 'sudo rm -rf /tmp/x', 'sudo -i', 'systemctl restart nginx',
    'kubectl delete pod web-1', 'docker rm web', 'mysql -uroot -pS3cret', 'curl -u admin:pw http://x',
    'export TOKEN=abc', 'TOKEN=abc ./run.sh', 'echo hi > /etc/motd', 'ps -ef | grep java', 'ls; reboot',
    'cat $(which x)', 'vault read secret/app', 'git push --force', ' df -h', 'df -h ', 'ls',
    'cat /srv/keys/AKIAIOSFODNN7EXAMPLE1', 'ssh root@10.0.0.1', 'Remove-Item x', 'Stop-Service spooler',
    'shutdown -r now', 'passwd', 'echo 한글', 'x'.repeat(201), null,
    // An option before the verb, a path before the name, a writing argument, an unknown command.
    'kubectl -n qa delete pod demo', '/usr/bin/systemctl restart demo', 'find . -delete',
    'find . -name x -exec rm x +', 'git -C /srv push', 'docker --context prod rm web', 'hostname web2',
    'date -s 2020-01-01', 'ip addr add 10.0.0.9 dev eth0', 'journalctl --vacuum-time=1s',
    'timedatectl set-time 00:00', 'some-new-tool --list', 'crontab -r']) {
    assert.equal(Autosuggest.isLearnable(text), false, String(text));
  }
});

test('a fault in the feature turns it off and leaves the keys alone', async () => {
  const f = fixture();
  f.engine.hooks.render = () => { throw new Error('render failed'); };
  await f.write('$ ');
  await f.type('df');
  assert.equal(f.engine.level, 0);
  assert.equal(f.engine.key(backTab), false);
});

test('off means off', async () => {
  const f = fixture({ level: 0 });
  await f.write('\x1b]133;B\x07$ ');
  await f.type('df');
  assert.equal(f.ghost(), null);
  assert.equal(f.engine.key(backTab), false);
});

(function (root, factory) {
  'use strict';
  if (typeof module === 'object' && module.exports) {
    module.exports = factory();
  } else {
    root.SuttyAutosuggest = factory();
  }
}(typeof window === 'object' ? window : globalThis, function () {
  'use strict';

  // DRAFT for #300 (not approved for release). Inline command suggestions for the raw terminal.
  //
  // The page never guesses from the look of a prompt. A suggestion is shown only when the text
  // between a known start point and the cursor is exactly what the engine expects there:
  //   cert: the shell marked its prompt (OSC 133;B), so the line belongs to a shell.
  //   echo: no marker. The keys typed since Enter came back unchanged at the cursor.
  // Plain keys are never delayed or changed. Tab always goes to the shell. Only Shift+Tab is
  // taken, and only on a line the engine has verified.

  const minimumInput = 2;
  const maximumCommand = 200;
  const maximumHistory = 400;
  const maximumRows = 3;
  // How long the screen may lag behind the keys before the line is given up.
  const patience = 1500;
  const printable = /^[\x20-\x7e]+$/;

  // Order is rank: the first entry that starts with the input is the one shown.
  // Read-only commands. An entry that needs an argument ends before it, with a space.
  const unix = [
    'ls -al', 'ls -ltr', 'pwd', 'ps -ef', 'uname -a', 'hostname', 'whoami', 'date', 'uptime',
    'env | sort', 'crontab -l', 'ulimit -a', 'netstat -an', 'tail -f ', 'tail -n 100 ',
    'grep -n ', 'find . -name ', 'cat /etc/hosts', 'history | tail -50', 'which ', 'du -sk * | sort -n'
  ];
  const seeds = {
    unix,
    linux: [
      'df -h', 'free -h', 'ps aux', 'ss -lntup', 'ip addr', 'ip route', 'lsblk', 'lscpu', 'nproc',
      'du -sh *', 'top -b -n 1 | head -20', 'dmesg -T | tail -50', 'vmstat 1 5', 'iostat -x 1 3',
      'journalctl --no-pager -n 100', 'journalctl --no-pager -u ', 'systemctl status ',
      'systemctl list-units --failed', 'timedatectl', 'getenforce', 'last -n 20',
      'cat /etc/os-release', 'docker ps', 'docker ps -a', 'docker images', 'docker logs --tail 100 ',
      'docker compose ps', 'kubectl get pods -A', 'kubectl get nodes -o wide', 'kubectl get svc -A',
      'kubectl describe pod ', 'kubectl logs --tail=100 ', 'kubectl top nodes', 'crictl ps', 'podman ps'
    ].concat(unix),
    // AIX has no free, ss, ip or journalctl. A Linux entry there would only mislead.
    aix: [
      'df -g', 'lsdev -Cc disk', 'lspv', 'lsvg', 'lsvg -o', 'lsfs', 'lsps -a', 'errpt | head -20',
      'lparstat -i', 'prtconf', 'oslevel -s', 'lssrc -a', 'lssrc -s ', 'svmon -G', 'vmstat 1 5',
      'iostat 1 3', 'netstat -in', 'ifconfig -a', 'lsattr -El ', 'lslpp -l | grep ', 'who -b'
    ].concat(unix),
    powershell: [
      'Get-ChildItem', 'Get-ChildItem -Force', 'Get-Service', 'Get-Process', 'Get-Location', 'Get-Date',
      'Get-NetIPAddress', 'Get-NetTCPConnection -State Listen', 'Get-Content -Tail 100 ', 'Get-PSDrive',
      'Get-Volume', 'Get-Disk', 'Get-ComputerInfo', 'Get-History', 'Get-Command ', 'Get-Help ',
      'Test-NetConnection ', 'Resolve-DnsName ', 'Select-String -Pattern ', '$PSVersionTable',
      'ipconfig /all', 'systeminfo', 'hostname', 'whoami', 'tasklist', 'netstat -ano'
    ],
    cmd: [
      'dir', 'dir /a', 'ipconfig', 'ipconfig /all', 'tasklist', 'systeminfo', 'netstat -ano', 'hostname',
      'whoami', 'whoami /groups', 'ping ', 'tracert ', 'nslookup ', 'type ', 'findstr /s /i ', 'where ',
      'sc query', 'echo %PATH%', 'ver', 'set', 'chcp', 'date /t', 'time /t'
    ]
  };

  // A command that takes credentials, opens another input, or changes or removes something.
  const deniedCommands = new Set([
    // Credentials, or another program that then reads the keyboard.
    'curl', 'wget', 'mysql', 'mysqldump', 'psql', 'mongo', 'mongosh', 'redis-cli', 'sqlplus', 'db2',
    'sshpass', 'ssh', 'scp', 'sftp', 'ftp', 'telnet', 'openssl', 'gpg', 'htpasswd', 'passwd', 'chpasswd',
    'kinit', 'vault', 'aws', 'az', 'gcloud', 'ldapsearch', 'expect', 'su', 'login', 'export', 'read',
    'setx', 'runas', 'cmdkey', 'net', 'python', 'python3', 'node', 'irb', 'bash', 'sh', 'ksh', 'zsh',
    'pwsh', 'powershell', 'cmd', 'vi', 'vim', 'nano', 'emacs',
    // Destructive or state-changing.
    'rm', 'rmdir', 'dd', 'fdisk', 'parted', 'wipefs', 'shred', 'shutdown', 'reboot', 'halt', 'poweroff',
    'init', 'telinit', 'kill', 'killall', 'pkill', 'mv', 'cp', 'chmod', 'chown', 'chgrp', 'truncate',
    'useradd', 'userdel', 'usermod', 'groupdel', 'iptables', 'firewall-cmd', 'ufw', 'crontab', 'tee',
    'del', 'erase', 'rd', 'format', 'taskkill', 'reg', 'diskpart', 'bcdedit', 'iex',
    'rmdev', 'rmlv', 'rmvg', 'rmfs', 'reducevg', 'exportvg', 'varyoffvg', 'stopsrc', 'startsrc', 'chdev'
  ]);
  const deniedPatterns = [
    /^mkfs/i,
    /^(remove|stop|restart|set|clear|disable|enable|uninstall|install|format|invoke|start|new|add|move|copy|rename|reset|suspend|unregister|register|update)-/i,
    /^(systemctl|service)\b.*\b(stop|start|restart|reload|disable|enable|mask|unmask|kill|isolate|poweroff|reboot|halt|edit|set-property|daemon-reload)\b/i,
    /^(docker|podman|nerdctl|crictl)\s+(rm|rmi|stop|kill|restart|start|run|exec|login|logout|push|pull|build|system|volume|network|compose\s+(up|down|rm|stop|restart|exec|run))\b/i,
    /^(kubectl|oc)\s+(delete|apply|create|replace|patch|edit|drain|cordon|uncordon|scale|rollout|exec|run|cp|label|annotate|taint|config|set|expose|autoscale)\b/i,
    /^helm\s+(install|upgrade|uninstall|delete|rollback|repo|registry|push)\b/i,
    /^git\s+(push|reset|clean|checkout|rebase|merge|commit|clone|pull|restore|stash|branch\s+-[dD])\b/i,
    /^sc\s+(stop|start|delete|config|create|pause|continue|failure)\b/i,
    /^(apt|apt-get|yum|dnf|zypper|rpm|dpkg|pip|pip3|npm|gem|brew|installp)\s+(-[ieUF]\w*|install|remove|erase|purge|update|upgrade|uninstall|autoremove)\b/i
  ];
  const secretWords = /pass(word|wd|phrase)?|secret|token|api[-_]?key|credential|bearer|authorization|private[-_]?key|access[-_]?key|cookie|session[-_]?id/i;

  // Whether a line that succeeded may be remembered. In doubt it is not.
  function isLearnable(text) {
    if (typeof text !== 'string' || text.length < 3 || text.length > maximumCommand) return false;
    // A leading space is how shell users say "do not keep this".
    if (!printable.test(text) || text !== text.trim()) return false;
    // More than one command, redirection, substitution, escapes: the outcome belongs to no single text.
    if (/[|;&<>`\\]|\$\(|\$\{/.test(text)) return false;
    if (/^[A-Za-z_][A-Za-z0-9_]*=/.test(text)) return false;
    if (secretWords.test(text) || /:\/\/[^/\s:@]+:[^/\s@]+@/.test(text)) return false;
    const words = text.split(/\s+/);
    // A long word of letters and digits looks like a key, a hash or an identifier.
    if (words.some(word => word.length >= 20 && /^[A-Za-z0-9+/=_-]+$/.test(word) &&
        /[A-Za-z]/.test(word) && /\d/.test(word))) return false;
    let command = text;
    if (/^sudo\s/i.test(command)) {
      // "sudo -i", "sudo -u name ..." and the like are not read further.
      if (words.length < 2 || words[1].startsWith('-')) return false;
      command = command.replace(/^sudo\s+/i, '');
    }
    const first = command.split(/\s+/)[0].replace(/^.*[\\/]/, '').replace(/\.exe$/i, '').toLowerCase();
    if (!first || deniedCommands.has(first)) return false;
    return !deniedPatterns.some(pattern => pattern.test(command));
  }

  class Autosuggest {
    // hooks.send(text): types accepted text into this terminal's shell.
    // hooks.learn(text): reports a line whose success the shell confirmed.
    // hooks.render(ghost): draws { text, x, line } after the cursor, or removes it for null.
    constructor(terminal, hooks) {
      this.terminal = terminal;
      this.hooks = hooks;
      this.level = 0;
      this.echoAllowed = false;
      this.ignoreCase = false;
      this.nonce = '';
      this.items = [];
      this.keys = [];
      this.line = null;
      this.ghost = null;
      this.submitted = null;
      this.plain = false;
      this.typeAhead = false;
      this.acceptUntil = 0;
      this.heldBackTab = false;
      this.now = hooks.now || (() => Date.now());
      terminal.parser.registerOscHandler(133, data => { this.guard(() => this.promptMark(data)); return false; });
      terminal.parser.registerOscHandler(777, data => { this.guard(() => this.status(data)); return false; });
      terminal.onWriteParsed(() => this.guard(() => this.afterWrite()));
      terminal.onResize(() => this.guard(() => this.spoil()));
    }

    // A fault here must never reach typing. The feature turns itself off instead.
    guard(action) {
      try { return action(); } catch (error) {
        this.level = 0;
        // The drawing itself may be what failed, so it gets one more try and no more.
        this.ghost = null;
        try { this.hooks.render(null); } catch { /* Nothing else to do. */ }
        try { this.clear(); this.hooks.fault?.(error); } catch { /* Nothing else to do. */ }
        return false;
      }
    }

    // level 0 off, 1 built-in commands, 2 built-in + learned. shell selects the built-in list.
    // echo: lines without a prompt marker may be used. nonce: secret of this session's shell
    // integration, empty when there is none. items: learned commands, best first.
    configure(config) {
      this.guard(() => {
        const level = config && [1, 2].includes(config.level) ? config.level : 0;
        const seed = seeds[config?.shell] || [];
        this.ignoreCase = config?.shell === 'powershell' || config?.shell === 'cmd';
        this.echoAllowed = level > 0 && config?.echo === true;
        this.nonce = typeof config?.nonce === 'string' && /^[0-9a-f]{16,64}$/.test(config.nonce) ? config.nonce : '';
        const learned = level === 2 && Array.isArray(config?.items)
          ? config.items.filter(item => typeof item === 'string' && item.length >= 3 &&
              item.length <= maximumCommand && printable.test(item)).slice(0, maximumHistory)
          : [];
        this.items = [...new Set(learned.concat(seed))];
        this.keys = this.ignoreCase ? this.items.map(item => item.toLowerCase()) : this.items;
        const wasOff = this.level === 0;
        this.level = level;
        if (!level) this.clear();
        else if (wasOff && this.echoAllowed && !this.line) this.line = this.newLine('echo');
        else if (this.line && !this.line.dirty) this.afterWrite();
      });
    }

    // The screen was reset or the session reconnected.
    reset() {
      this.guard(() => {
        this.clear();
        if (this.level && this.echoAllowed) this.line = this.newLine('echo');
      });
    }

    clear() {
      this.hide();
      const line = this.line;
      const submitted = this.submitted;
      this.line = null;
      this.submitted = null;
      this.drop(line);
      this.drop(submitted);
      this.plain = false;
      this.typeAhead = false;
      this.acceptUntil = 0;
    }

    newLine(mode) {
      return { mode, marker: null, x: 0, text: '', anchored: false, sync: false, dirty: false, pasted: false,
        pending: 0, touched: 0 };
    }

    drop(line) {
      if (line?.marker && line !== this.submitted && line !== this.line) line.marker.dispose();
    }

    replaceLine(line) {
      const previous = this.line;
      this.line = line;
      this.drop(previous);
    }

    get alternate() { return this.terminal.buffer.active.type === 'alternate'; }

    // The start point of a line is where the cursor is when the first key of that line is sent.
    anchor(line) {
      const buffer = this.terminal.buffer.active;
      line.marker = this.terminal.registerMarker(0);
      line.x = buffer.cursorX;
      line.anchored = true;
      if (!line.marker) line.dirty = true;
      // Keys typed before this prompt may have been printed after it. Then the start is not known.
      if (line.mode === 'cert' && line.typeAhead &&
          (line.promptX !== line.x || line.promptY !== buffer.baseY + buffer.cursorY)) line.dirty = true;
    }

    // Text from the start point to `endX` on the cursor's row, or to the end of that row.
    read(line, toEnd) {
      const buffer = this.terminal.buffer.active;
      if (!line.marker || line.marker.isDisposed || line.marker.line < 0) return null;
      const startY = line.marker.line;
      const endY = toEnd ? startY + maximumRows : buffer.baseY + buffer.cursorY;
      if (endY < startY || (!toEnd && endY - startY > maximumRows)) return null;
      if (!toEnd && endY === startY && buffer.cursorX < line.x) return null;
      let text = '';
      for (let y = startY; y <= endY; y++) {
        const row = buffer.getLine(y);
        if (!row) return toEnd ? text : null;
        if (y > startY && !row.isWrapped) {
          if (toEnd) break;
          return null;
        }
        const from = y === startY ? line.x : 0;
        const to = !toEnd && y === endY ? buffer.cursorX : this.terminal.cols;
        text += row.translateToString(false, from, to);
      }
      return text;
    }

    // --- Shell markers -------------------------------------------------------------------

    // Noted even while the feature is off, so that turning it on works at the prompt already shown.
    promptMark(data) {
      if (typeof data !== 'string' || data[0] !== 'B') return;
      const buffer = this.terminal.buffer.active;
      const line = this.newLine('cert');
      line.promptX = buffer.cursorX;
      line.promptY = buffer.baseY + buffer.cursorY;
      line.typeAhead = this.typeAhead;
      this.typeAhead = false;
      this.hide();
      this.replaceLine(line);
      this.plain = false;
      // A result that did not arrive before the next prompt is not coming.
      const stale = this.submitted;
      this.submitted = null;
      this.drop(stale);
    }

    // "sutty-cmd;<nonce>;0" from this session's own integration: the last command succeeded.
    status(data) {
      if (!this.nonce || typeof data !== 'string') return;
      const prefix = 'sutty-cmd;' + this.nonce + ';';
      if (!data.startsWith(prefix)) return;
      const submitted = this.submitted;
      this.submitted = null;
      if (!submitted) return;
      const shown = this.read(submitted, true);
      this.drop(submitted);
      if (this.level !== 2 || data.slice(prefix.length) !== '0' || shown === null) return;
      // The line still on the screen must be the line that was sent.
      if (shown.trimEnd() === submitted.text && isLearnable(submitted.text)) this.hooks.learn?.(submitted.text);
    }

    // --- Input ---------------------------------------------------------------------------

    // Called after the input was posted to the host. kind: 'typed' or 'paste'.
    input(data, kind) {
      this.guard(() => {
        if (typeof data !== 'string' || !data) return;
        if (!this.level) {
          // Keys the engine did not follow: this line's text is not known any more.
          if (this.line) this.line.dirty = true;
          return;
        }
        this.acceptUntil = 0;
        if (!this.line || this.line.mode !== 'cert') this.typeAhead = true;
        if (kind === 'paste') return this.control(true);
        if (data === '\r') return this.enter();
        if (data === '\x03') return this.cancel();
        if (data === '\x7f' || data === '\x08') return this.erase();
        if (printable.test(data)) return this.typed(data);
        this.control(false);
      });
    }

    begin() {
      const line = this.line;
      if (!line || line.dirty) return null;
      if (this.alternate) { line.dirty = true; return null; }
      if (!line.anchored) this.anchor(line);
      return line.dirty ? null : line;
    }

    typed(text) {
      const line = this.begin();
      if (!line) { this.hide(); this.plain = false; return; }
      this.plain = true;
      if (line.sync) {
        // The shell changed the line itself (history, completion). Take what the screen shows now.
        const seen = this.read(line, false);
        if (seen === null) { line.dirty = true; this.hide(); return; }
        line.text = seen;
        line.sync = false;
      }
      line.text += text;
      this.touch(line, text.length);
      const ghost = this.ghost;
      if (ghost && ghost.text.length > text.length && this.same(ghost.text.slice(0, text.length), text)) {
        // Typing along the suggestion: the rest stays where it is, so nothing flickers.
        this.show({ text: ghost.text.slice(text.length), x: ghost.x + text.length, line: ghost.line });
      } else this.hide();
    }

    erase() {
      const line = this.begin();
      this.hide();
      if (!line) { this.plain = false; return; }
      this.plain = true;
      if (!line.sync && line.text) {
        line.text = line.text.slice(0, -1);
        this.touch(line, 1);
      }
    }

    touch(line, count) {
      line.pending += count;
      line.touched = this.now();
    }

    // Arrows, Tab, Ctrl keys, escape sequences, pastes: the shell decides what the line becomes.
    control(pasted) {
      this.hide();
      this.plain = false;
      const line = this.line;
      if (!line) return;
      if (pasted) line.pasted = true;
      if (line.mode === 'echo') { line.dirty = true; return; }
      if (!line.anchored) this.anchor(line);
      line.sync = true;
    }

    cancel() {
      this.hide();
      this.plain = false;
      const stale = this.submitted;
      this.submitted = null;
      this.drop(stale);
      if (this.line?.mode === 'cert') this.line.dirty = true;
      else this.replaceLine(this.echoAllowed ? this.newLine('echo') : null);
    }

    enter() {
      this.hide();
      this.plain = false;
      const line = this.line;
      const stale = this.submitted;
      this.submitted = null;
      this.drop(stale);
      if (this.level === 2 && this.nonce && line?.mode === 'cert' && line.anchored &&
          !line.dirty && !line.pasted) {
        if (line.sync) line.text = (this.read(line, false) || '').trimEnd();
        if (line.text) this.submitted = line;
      }
      this.line = this.echoAllowed ? this.newLine('echo') : null;
      this.drop(line);
    }

    // Anything that moves text around makes the start point unreliable until the next line.
    spoil() {
      this.hide();
      this.acceptUntil = 0;
      const line = this.line;
      if (!line || !line.anchored) return;
      if (line.text || line.sync) line.dirty = true;
      else {
        // Nothing typed yet: the next key simply takes a new start point.
        line.marker?.dispose();
        line.marker = null;
        line.anchored = false;
      }
    }

    // --- Output --------------------------------------------------------------------------

    afterWrite() {
      const line = this.line;
      if (!this.level || !line || !line.anchored || line.dirty) {
        if (this.ghost) this.hide();
        return;
      }
      if (this.alternate || this.terminal.modes.mouseTrackingMode !== 'none') {
        line.dirty = true;
        this.hide();
        return;
      }
      const seen = this.read(line, false);
      if (seen === null) { line.dirty = true; this.hide(); return; }
      if (line.sync) line.text = seen;
      else if (seen !== line.text) {
        // Keys or erasures on their way: nothing is decided until the screen catches up.
        if (line.pending && this.now() - line.touched < patience) return;
        if (line.mode === 'cert') { line.sync = true; line.text = seen; } else { line.dirty = true; this.hide(); return; }
      }
      line.pending = 0;
      this.suggest(line);
      if (this.acceptUntil) {
        const due = this.acceptUntil;
        this.acceptUntil = 0;
        if (this.ghost && this.now() <= due) this.accept();
      }
    }

    same(first, second) {
      return this.ignoreCase ? first.toLowerCase() === second.toLowerCase() : first === second;
    }

    match(text) {
      if (text.length < minimumInput || text.length >= maximumCommand || !printable.test(text)) return null;
      const key = this.ignoreCase ? text.toLowerCase() : text;
      for (let index = 0; index < this.keys.length; index++) {
        if (this.keys[index].length > key.length && this.keys[index].startsWith(key)) return this.items[index];
      }
      return null;
    }

    suggest(line) {
      const candidate = this.match(line.text);
      if (!candidate) return this.hide();
      const buffer = this.terminal.buffer.active;
      const suffix = candidate.slice(line.text.length);
      const x = buffer.cursorX;
      const row = buffer.getLine(buffer.baseY + buffer.cursorY);
      // Shown only as a whole, and only over empty cells: never over a shell's own suggestion,
      // a right-hand prompt, or the rest of a line that is being edited in the middle.
      if (!row || x + suffix.length > this.terminal.cols ||
          row.translateToString(false, x, x + suffix.length).trim() !== '') return this.hide();
      this.show({ text: suffix, x, line: buffer.baseY + buffer.cursorY });
    }

    show(ghost) {
      const current = this.ghost;
      if (current && current.text === ghost.text && current.x === ghost.x && current.line === ghost.line) return;
      this.ghost = ghost;
      this.hooks.render(ghost);
    }

    hide() {
      if (!this.ghost) return;
      this.ghost = null;
      this.hooks.render(null);
    }

    // Focus left the terminal, or an input method started composing.
    pause() { this.guard(() => { this.hide(); this.acceptUntil = 0; }); }
    resume() { this.guard(() => this.afterWrite()); }

    // --- Shift+Tab -----------------------------------------------------------------------

    verified(line) {
      return !!line && line.anchored && !line.dirty && this.read(line, false) === line.text;
    }

    accept() {
      const ghost = this.ghost;
      const line = this.line;
      if (!ghost || !line) return;
      this.hide();
      line.text += ghost.text;
      this.touch(line, ghost.text.length);
      this.plain = true;
      // Printable text only: no Tab, no Enter, no escape. The user still presses Enter.
      this.hooks.send(ghost.text);
    }

    // True when the key was taken and must not reach the shell. Call for keydown only.
    key(event) {
      return this.guard(() => {
        if (!this.level || event.key !== 'Tab' || !event.shiftKey || event.ctrlKey || event.altKey || event.metaKey) {
          return false;
        }
        // A held key acts once. Its repeats follow the first press.
        if (event.repeat) return this.heldBackTab;
        this.heldBackTab = false;
        if (this.alternate) return false;
        const line = this.line;
        if (this.ghost) {
          if (this.verified(line)) this.accept();
          // The screen has not caught up with the last keys yet. Accept once it has, briefly.
          else this.acceptUntil = this.now() + 600;
          return this.heldBackTab = true;
        }
        // On a typed line with nothing to offer the key does nothing. It would otherwise send
        // Esc [ Z, which shells without that binding (AIX ksh among them) take as stray input.
        return this.heldBackTab = !!line && line.anchored && !line.dirty && !line.sync &&
          line.text.length > 0 && this.plain;
      }) === true;
    }
  }

  Autosuggest.seeds = seeds;
  Autosuggest.isLearnable = isLearnable;
  return Autosuggest;
}));

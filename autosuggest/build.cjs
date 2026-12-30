'use strict';

// Turns autosuggest/commands.json (the reviewed source) into the ordered lists the terminal page
// searches, and refuses a source that breaks the R17 dictionary rules (docs/PRODUCT_SPEC.md §5).
//
//   node autosuggest/build.cjs            write the Windows terminal asset
//   node autosuggest/build.cjs --check    fail when the source has a problem or the asset is stale
//   node autosuggest/build.cjs --report   print, per entry, where it is first shown and what it saves
//
// The checks are a net under review, not a replacement for it: they know the syntax that joins
// commands and the writing forms of a few well-known tools, nothing more.

const fs = require('node:fs');
const path = require('node:path');
const search = require('../src/sutty.UI/Assets/Terminal/sutty-autosuggest-search.js');

const sourcePath = path.join(__dirname, 'commands.json');
const assetPath = path.join(__dirname, '..', 'src', 'sutty.UI', 'Assets', 'Terminal', 'sutty-autosuggest-data.js');

const commandName = /^[A-Za-z$][A-Za-z0-9._-]*$/;
const slots = /^\{[a-z][a-z0-9-]*\}( \{[a-z][a-z0-9-]*\})*$/;
// The same characters the page drops at load. "|" alone is allowed and checked per segment.
const joining = /[;&<>`\\'"]|\$[({]|\|\|/;

// Never registered, in any group, whatever follows (R17: 무조건 제외).
const never = new Set([
  'rm', 'rmdir', 'dd', 'kill', 'pkill', 'killall', 'shutdown', 'reboot', 'halt', 'poweroff', 'init',
  'fdisk', 'parted', 'wipefs', 'shred', 'truncate', 'mkswap',
  'del', 'erase', 'rd', 'format', 'taskkill', 'diskpart'
]);
const neverStarts = ['mkfs', 'remove-', 'stop-', 'restart-', 'clear-', 'set-', 'new-', 'invoke-', 'start-'];
const neverPairs = new Set([
  'kubectl delete', 'oc delete', 'systemctl restart', 'systemctl stop', 'systemctl start', 'systemctl reboot',
  'systemctl poweroff', 'systemctl halt', 'systemctl kill', 'systemctl disable', 'systemctl enable',
  'systemctl mask', 'systemctl isolate'
]);

// Tools whose first words choose what they do. In a lookup group the words before the first
// option must be one of these, exactly; "*" stands for one or more object names. An option
// before the verb ("kubectl -n qa delete") is refused, since nothing here follows it.
const readVerbs = {
  systemctl: ['status', 'status *', 'show', 'cat', 'list-units', 'list-unit-files', 'list-timers', 'is-active',
    'is-enabled', 'is-failed'],
  kubectl: ['get *', 'describe *', 'logs', 'top *', 'version', 'explain', 'api-resources', 'cluster-info',
    'config get-contexts', 'config current-context', 'config view'],
  docker: ['ps', 'images', 'logs', 'inspect', 'version', 'info', 'port', 'stats', 'top', 'compose ps',
    'compose logs', 'network ls', 'volume ls', 'system df'],
  crictl: ['ps', 'pods', 'images', 'logs', 'inspect', 'version', 'info', 'stats'],
  helm: ['list', 'status', 'history', 'version'],
  git: ['status', 'log', 'diff', 'show', 'branch', 'remote'],
  ip: ['addr', 'route', 'link', 'neigh'],
  openstack: ['* list', '* show'],
  dnf: ['list installed', 'list available', 'repolist', 'history', 'info', 'search', 'check-update', 'provides'],
  apt: ['list', 'show', 'search', 'policy'],
  'apt-cache': ['policy', 'show', 'search'],
  nmcli: ['device status', 'connection show', 'general status'],
  chronyc: ['sources', 'tracking'],
  ufw: ['status', 'status verbose', 'status numbered'],
  resolvectl: ['status'],
  timedatectl: ['status', 'show'],
  hostnamectl: ['status'],
  sc: ['query', 'queryex', 'qc']
};
readVerbs.oc = readVerbs.kubectl;
readVerbs.podman = readVerbs.nerdctl = readVerbs.docker;
readVerbs.yum = readVerbs.dnf;

// A reading command with an argument that writes, deletes or runs something.
const writingArguments = {
  find: /^-(delete|exec|execdir|ok|okdir|fprint|fprint0|fprintf|fls)$/,
  journalctl: /^--(vacuum|rotate|flush|sync|relinquish|setup-keys|update-catalog)/,
  dmesg: /^(-[a-zA-Z]*[cCDEn]|--(clear|read-clear|console-))/,
  sort: /^(-o|--output)/,
  git: /^(-[dDmMcC]|--(delete|move|copy|set-upstream|unset-upstream|edit-description))/
};
// A command that reads only in a few forms: every fixed argument must match.
const onlyArguments = {
  crontab: /^-l$/,
  rpm: /^(-q[a-z]*|--last)$/,
  dpkg: /^-[lLsS]$/,
  'firewall-cmd': /^--(state|list-[a-z-]+|get-[a-z-]+|query-[a-z-]+)(=|$)/,
  hostname: /^-[a-zA-Z]$/,
  ifconfig: /^-a$/,
  ulimit: /^-a$/,
  sysctl: /^-a$/,
  tar: /^-t[a-z]*$/,
  unzip: /^-l$/,
  date: /^(\+.*|\/t)$/
};
// Without one of their reading arguments these write, or read what to write from the terminal.
const needsArgument = new Set(['crontab', 'rpm', 'dpkg', 'firewall-cmd', 'sysctl', 'tar', 'unzip']);
// With an operand these set a value instead of showing it.
const noOperand = new Set(['hostname', 'date']);
// What may stand to the right of a pipe.
const filters = {
  unix: new Set(['grep', 'head', 'tail', 'sort', 'uniq', 'wc', 'less', 'more']),
  powershell: new Set(['select-string', 'sort-object', 'select-object', 'measure-object', 'format-table',
    'format-list', 'findstr']),
  cmd: new Set(['findstr', 'find', 'more', 'sort'])
};
const readCmdlets = /^(get|test|resolve|select|measure|format|sort)-/;
// A change entry needs its name here as well as in the source. Adding one is a second,
// deliberate step: each was checked to fail without the argument it ends before.
const changeCommands = new Set(['tar', 'cp', 'mkdir', 'chmod', 'chown', 'ln', 'scp', 'rsync', 'gunzip', 'gzip',
  'chgrp', 'touch', 'wget']);

function isNever(words) {
  const name = words[0].toLowerCase();
  return never.has(name) || neverStarts.some(start => name.startsWith(start)) ||
    (words.length > 1 && neverPairs.has(name + ' ' + words[1]));
}

function verbsAllowed(allowed, words) {
  const verbs = [];
  for (const word of words) {
    if (word.startsWith('-')) break;
    verbs.push(word);
  }
  if (!verbs.length) return words.length === 0;
  return allowed.some(pattern => {
    const parts = pattern.split(' ');
    if (parts[parts.length - 1] === '*') {
      return verbs.length >= parts.length && parts.slice(0, -1).every((part, at) => verbs[at] === part);
    }
    if (parts[0] === '*') {
      return verbs.length >= parts.length && verbs[verbs.length - 1] === parts[parts.length - 1];
    }
    return verbs.join(' ') === pattern;
  });
}

// One tail of one command becomes the text that is offered: everything before the first slot.
// "{name}" marks what the user supplies. Text after it could never be offered, so it is refused.
function expand(cmd, tail) {
  const at = tail.indexOf('{');
  const fixed = at < 0 ? tail : tail.slice(0, at);
  const after = at < 0 ? '' : tail.slice(at);
  if (/[{}]/.test(fixed) || (after && !slots.test(after))) return null;
  const text = fixed === '' ? cmd + (after ? ' ' : '') : cmd + ' ' + fixed;
  return { text, slot: after !== '' };
}

function checkEntry(family, kind, cmd, entry) {
  const text = entry.text;
  if (!search.isUsableEntry(text)) return 'is not plain single-spaced text the page accepts';
  if (joining.test(text)) return 'joins, redirects or substitutes commands';
  const segments = text.split('|').map(part => part.trim());
  if (segments.some(part => part === '')) return 'has an empty side of a pipe';
  const parts = segments.map(part => part.split(' '));
  if (parts.some(isNever)) return 'names a command that is never registered';
  const name = cmd.toLowerCase();
  const fixed = parts[0].slice(1);

  if (kind === 'change') {
    if (!changeCommands.has(name)) return 'is not a command allowed in a change group';
    if (!entry.slot) return 'changes something and does not end before a required argument';
    if (segments.length > 1) return 'pipes from a change entry';
    return null;
  }
  if (changeCommands.has(name) && !onlyArguments[name]) return 'belongs in a change group';
  if (family === 'powershell' && name.includes('-') && !readCmdlets.test(name)) return 'is not a reading cmdlet';
  if (readVerbs[name] && !verbsAllowed(readVerbs[name], fixed)) return 'uses a verb that is not known to only read';
  if (writingArguments[name] && fixed.some(word => writingArguments[name].test(word))) {
    return 'has an argument that writes, deletes or runs';
  }
  if (onlyArguments[name] && !fixed.every(word => onlyArguments[name].test(word))) {
    return 'has an argument outside the reading forms of this command';
  }
  if (needsArgument.has(name) && !fixed.length) return 'has no reading argument';
  if (noOperand.has(name) && entry.slot) return 'takes an operand that sets a value';
  for (const words of parts.slice(1)) {
    const filter = words[0].toLowerCase();
    if (!filters[family] || !filters[family].has(filter)) return 'pipes into something that is not a known filter';
    if (writingArguments[filter] && words.slice(1).some(word => writingArguments[filter].test(word))) {
      return 'pipes into a filter argument that writes';
    }
  }
  return null;
}

// source: the parsed commands.json. Returns { data, problems }; data is what the page loads.
// Order is taken only from arrays: group, then command, then tail. Nothing depends on the order
// in which a JSON parser lists object keys.
function compile(source) {
  const problems = [];
  const data = { version: 1, sets: {} };
  if (!source || typeof source !== 'object' || !Array.isArray(source.sets)) {
    return { data, problems: ['source: "sets" must be an array'] };
  }
  for (const set of source.sets) {
    const family = set && set.name;
    if (!['unix', 'powershell', 'cmd'].includes(family) || data.sets[family]) {
      problems.push(`set ${JSON.stringify(family)}: unknown or repeated set name`);
      continue;
    }
    const lists = { lookup: [], change: [] };
    const seen = new Map();
    const groups = new Set();
    let changeStarted = false;
    for (const group of Array.isArray(set.groups) ? set.groups : []) {
      const where = `${family}/${group && group.group}`;
      const kind = group && group.kind === 'change' ? 'change' : 'lookup';
      if (!group || typeof group.group !== 'string' || groups.has(group.group) ||
          (group.kind !== undefined && group.kind !== 'change') || !Array.isArray(group.commands)) {
        problems.push(`${where}: a group needs a unique name, a commands array and no kind other than "change"`);
        continue;
      }
      groups.add(group.group);
      if (kind === 'change') changeStarted = true;
      else if (changeStarted) problems.push(`${where}: lookup groups come before change groups`);
      for (const command of group.commands) {
        const cmd = command && command.cmd;
        if (typeof cmd !== 'string' || !commandName.test(cmd) || !Array.isArray(command.tails) || !command.tails.length) {
          problems.push(`${where}: ${JSON.stringify(cmd)} needs a plain name and a non-empty tails array`);
          continue;
        }
        for (const tail of command.tails) {
          const label = `${where}: ${cmd} ${JSON.stringify(tail)}`;
          const entry = typeof tail === 'string' && tail === tail.trim() ? expand(cmd, tail) : null;
          if (!entry) {
            problems.push(`${label} is malformed, or has fixed text after a {slot}`);
            continue;
          }
          const fault = checkEntry(family, kind, cmd, entry);
          if (fault) {
            problems.push(`${label} ${fault}`);
            continue;
          }
          const key = set.ignoreCase === true ? entry.text.toLowerCase() : entry.text;
          if (seen.has(key)) {
            // The same text in a later group is how categories overlap: the first keeps its
            // rank. Twice in one group is a slip of the author.
            if (seen.get(key) === where) problems.push(`${label} is repeated in its group`);
            continue;
          }
          seen.set(key, where);
          lists[kind].push(entry.text);
        }
      }
    }
    data.sets[family] = {
      ignoreCase: set.ignoreCase === true,
      sudo: set.sudo === true,
      lookup: lists.lookup,
      change: lists.change
    };
  }
  return { data, problems };
}

// Types each entry one character at a time, as a user following the suggestion would, and
// records the first length at which it is the one shown. saved = keys not typed, less the
// accept key. An entry that is never shown is dead weight unless it is there on purpose.
function report(data) {
  const rows = [];
  for (const [family, set] of Object.entries(data.sets)) {
    const index = search.createIndex(data, family);
    for (const text of set.lookup.concat(set.change)) {
      let shownAt = 0;
      let previous = null;
      for (let length = search.minimumInput; length < text.length && !shownAt; length += 1) {
        previous = search.suggest(index, text.slice(0, length), previous);
        if (previous && previous.entry === text) shownAt = length;
      }
      rows.push({ family, text, shownAt, saved: shownAt ? text.length - shownAt - 1 : 0 });
    }
  }
  return rows;
}

function render(data) {
  const banner = '// Generated by autosuggest/build.cjs from autosuggest/commands.json. Do not edit by hand.\n';
  const head = "(function (root, data) {\n  'use strict';\n  if (typeof module === 'object' && module.exports) {\n" +
    '    module.exports = data;\n  } else {\n    root.SuttyAutosuggestData = data;\n  }\n' +
    "}(typeof window === 'object' ? window : globalThis, ";
  return banner + head + JSON.stringify(data, null, 1) + '));\n';
}

function load() {
  return compile(JSON.parse(fs.readFileSync(sourcePath, 'utf8')));
}

if (require.main === module) {
  const mode = process.argv[2] || '';
  const { data, problems } = load();
  for (const problem of problems) console.error(problem);
  if (problems.length) process.exit(1);
  if (mode === '--report') {
    const rows = report(data);
    for (const row of rows) {
      const where = row.shownAt ? `shown at ${JSON.stringify(row.text.slice(0, row.shownAt))}` : 'never shown';
      console.log(`${row.family}\t${JSON.stringify(row.text)}\t${where}\tsaves ${row.saved}`);
    }
    const shown = rows.filter(row => row.shownAt);
    console.log(`${rows.length} entries, ${shown.length} shown, ${rows.length - shown.length} never shown, ` +
      `${shown.filter(row => row.saved >= 2).length} save two keys or more`);
  } else if (mode === '--check') {
    const current = fs.existsSync(assetPath) ? fs.readFileSync(assetPath, 'utf8').replace(/\r\n/g, '\n') : '';
    if (current !== render(data)) {
      console.error('sutty-autosuggest-data.js is stale. Run: node autosuggest/build.cjs');
      process.exit(1);
    }
  } else {
    fs.writeFileSync(assetPath, render(data));
  }
}

module.exports = { compile, report, render, load, sourcePath, assetPath };

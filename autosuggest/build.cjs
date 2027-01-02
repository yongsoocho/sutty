'use strict';

// Turns autosuggest/commands.json (the one hand-written source) into the ordered lists the
// terminal page searches, and refuses a source that breaks the R17 dictionary rules
// (docs/PRODUCT_SPEC.md §5). The generated script is committed next to the other terminal assets,
// so building, packaging and running the app never need Node.js. This tool is for whoever
// changes the dictionary, and for CI.
//
//   node autosuggest/build.cjs            regenerate sutty-autosuggest-data.js after editing the source
//   node autosuggest/build.cjs --check    fail when the source has a problem, or the committed
//                                         script is missing, hand-edited or stale
//   node autosuggest/build.cjs --out <f>  write the script somewhere else
//   node autosuggest/build.cjs --report   print, per entry, where it is first shown and what it saves
//
// The checks are a net under review, not a replacement for it: they know the syntax that joins
// commands and the forms listed below, nothing more.

const fs = require('node:fs');
const path = require('node:path');
const search = require('../src/sutty.UI/Assets/Terminal/sutty-autosuggest-search.js');

const sourcePath = path.join(__dirname, 'commands.json');
const assetPath = path.join(__dirname, '..', 'src', 'sutty.UI', 'Assets', 'Terminal', 'sutty-autosuggest-data.js');

const commandName = /^[A-Za-z$][A-Za-z0-9._-]*$/;
const slots = /^\{[a-z][a-z0-9-]*\}( \{[a-z][a-z0-9-]*\})*$/;

// R17 as approved on 2026-12-31: everyday operation commands are offered, lookups first. Only what
// can take down or wipe a whole system, or forces or widens a destructive action, is kept out.
// These are plain authoring rules. They do not judge risk and they block nothing the user types.
const never = new Set([
  'shutdown', 'reboot', 'poweroff', 'halt', 'init', 'telinit', 'dd', 'wipefs', 'shred', 'fdisk', 'parted',
  'sgdisk', 'mkswap', 'killall', 'pkill', 'truncate',
  'del', 'erase', 'rd', 'format', 'taskkill', 'diskpart'
]);
const neverStarts = ['mkfs', 'remove-', 'stop-', 'restart-', 'clear-', 'set-', 'new-', 'invoke-', 'start-'];
const neverPairs = new Set([
  'systemctl reboot', 'systemctl poweroff', 'systemctl halt', 'systemctl kexec', 'systemctl isolate',
  'systemctl emergency', 'systemctl rescue', 'systemctl hibernate', 'systemctl suspend',
  'kubeadm reset', 'nft flush', 'ufw reset', 'ufw disable', 'ceph osd purge', 'ceph osd destroy'
]);
// Forms that force, skip confirmation or widen a destructive action to everything.
const neverForms = [
  /(^| )--force(-[a-z-]+)?( |=|$)/, /(^| )--no-preserve-root/, /\bdestroy\b/, /(^| )--?auto-approve/,
  /(^| )(-y|--yes|--assumeyes|--assume-yes)( |$)/,
  /\b(delete|rm|rmi|remove|kill|stop|uninstall|purge|restart)\b.* (--all|-A|--all-namespaces)( |$)/,
  /^rm (?!-i( |$))/, /^kill .*-(9|KILL|SIGKILL)\b/, /^chmod .*\b777\b/, /^crontab -r/,
  /^(docker|podman|nerdctl|buildah|crictl) .*\b(prune|reset)\b/, /^(docker|podman|nerdctl) (rm|rmi) .*-f\b/,
  /^(docker|podman) compose down .*(-v|--volumes)\b/,
  /^git (push .*(-f\b|--force)|reset --hard|clean\b|branch -D\b)/,
  /^(kubectl|oc) delete (ns|namespace|namespaces|node|nodes|pv|crd|all)\b/, /^(kubectl|oc) delete .*--grace-period=0/,
  /^(iptables|ip6tables) .*(-F|--flush|-X)\b/, /^ceph osd pool (delete|rm)\b/, /^(hdfs|hadoop) .*-rm\b/,
  // P02: a whole server or VM stopping, restarting, pausing, being deleted or re-imaged, target typed or not.
  // Resize and the default cold migration shut down the instance. Only explicit live migration stays.
  /^openstack server (stop|reboot|rebuild|shelve|pause|suspend|delete|resize)\b/,
  /^openstack server migrate\b(?! --live-migration( |$))/, /^virsh (shutdown|reboot|reset|suspend|destroy)\b/,
  /^aws ec2 (stop|reboot|terminate)-instances\b/, /^az (vm|vmss) (stop|restart|deallocate|redeploy|reimage|delete)\b/,
  /^gcloud compute instances (stop|reset|suspend|delete)\b/, /^oci compute instance (action|terminate)\b/,
  /^vagrant (halt|reload|suspend|destroy)\b/, /^nova (stop|reboot|rebuild|pause|suspend|delete)\b/,
  /^(openstack server|virsh|az vm|gcloud compute instances) .*\b(terminate|poweroff|power-off)\b/,
  // The deprecated refresh command implies -auto-approve.
  /^(terraform|tofu) (state rm|refresh)\b/, /^aws .*\b(terminate-instances|delete-[a-z-]+|rb)\b/, /^(rsync) .*--delete/
];

// Keep the subcommands covered by neverPairs and neverForms in their reviewed positions.
const subcommandFirst = new Set([
  'systemctl', 'virsh', 'openstack', 'aws', 'az', 'gcloud', 'oci', 'vagrant', 'nova',
  'kubeadm', 'kubectl', 'oc', 'docker', 'podman', 'nerdctl', 'buildah', 'crictl',
  'nft', 'ufw', 'ceph', 'hdfs', 'hadoop', 'git', 'terraform', 'tofu'
]);

// Lookup groups are searched first, so what is in one must really only read. For tools whose
// first words choose what they do, the words before the first option must be one of these,
// exactly; "*" stands for one or more object names. Anything else belongs in a change group.
const readVerbs = {
  systemctl: ['status', 'status *', 'show', 'cat', 'list-units', 'list-unit-files', 'list-timers', 'list-sockets',
    'list-dependencies', 'is-active', 'is-enabled', 'is-failed', 'get-default'],
  kubectl: ['get *', 'describe *', 'logs', 'top *', 'version', 'explain', 'api-resources', 'api-versions',
    'cluster-info', 'config get-contexts', 'config current-context', 'config view', 'config get-clusters',
    'rollout status *', 'rollout history *', 'auth can-i', 'diff', 'kustomize'],
  docker: ['ps', 'images', 'logs', 'inspect', 'version', 'info', 'port', 'stats', 'top', 'history', 'diff',
    'events', 'search', 'compose ps', 'compose logs', 'compose config', 'compose images', 'compose top',
    'network ls', 'network inspect', 'volume ls', 'volume inspect', 'system df', 'image ls', 'container ls',
    'context ls', 'buildx ls'],
  crictl: ['ps', 'pods', 'images', 'logs', 'inspect', 'inspectp', 'version', 'info', 'stats', 'imagefsinfo'],
  helm: ['list', 'status', 'history', 'version', 'get values', 'get manifest', 'get all', 'repo list',
    'search repo', 'show values', 'show chart', 'template', 'lint', 'env', 'dependency list'],
  git: ['status', 'log', 'diff', 'show', 'branch', 'remote', 'stash list', 'tag', 'describe', 'blame', 'reflog',
    'config', 'rev-parse', 'ls-files', 'shortlog'],
  ip: ['addr', 'route', 'link', 'neigh'],
  openstack: ['* list', '* show', 'token issue'],
  dnf: ['list installed', 'list available', 'repolist', 'history', 'info', 'search', 'check-update', 'provides'],
  apt: ['list', 'show', 'search', 'policy'],
  'apt-cache': ['policy', 'show', 'search'],
  nmcli: ['device status', 'connection show', 'general status'],
  chronyc: ['sources', 'tracking'],
  ufw: ['status', 'status verbose', 'status numbered'],
  resolvectl: ['status'],
  timedatectl: ['status', 'show'],
  hostnamectl: ['status'],
  terraform: ['version', 'validate', 'plan', 'show', 'show *', 'output', 'state list', 'state show', 'providers',
    'workspace list', 'workspace show', 'graph'],
  sc: ['query', 'queryex', 'qc']
};
readVerbs.oc = readVerbs.kubectl.concat(['status', 'whoami', 'project', 'projects', 'adm top *']);
readVerbs.podman = readVerbs.docker.concat(['pod ps', 'pod ls', 'machine list']);
readVerbs.nerdctl = readVerbs.docker;
readVerbs.yum = readVerbs.dnf;
readVerbs.tofu = readVerbs.terraform;

// A reading command with an argument that writes, deletes or runs something.
const writingArguments = {
  find: /^-(delete|exec|execdir|ok|okdir|fprint|fprint0|fprintf|fls)$/,
  journalctl: /^--(vacuum|rotate|flush|sync|relinquish|setup-keys|update-catalog)/,
  dmesg: /^(-[a-zA-Z]*[cCDEn]|--(clear|read-clear|console-))/,
  sort: /^(-o|--output)/,
  sed: /^(-i|--in-place)/,
  git: /^(-[dDmMcC]|--(delete|move|copy|set-upstream|unset-upstream|edit-description|global|add|unset))/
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
// Any number of pipes may follow one another (R17 B as revised): each must lead into one of these.
const filters = {
  unix: new Set(['grep', 'head', 'tail', 'sort', 'uniq', 'wc', 'less', 'more']),
  powershell: new Set(['select-string', 'sort-object', 'select-object', 'measure-object', 'format-table',
    'format-list', 'findstr']),
  cmd: new Set(['findstr', 'find', 'more', 'sort'])
};
const readCmdlets = /^(get|test|resolve|select|measure|format|sort)-/;
// Commands that exist to change something. They go in a change group, whatever their arguments.
const writers = new Set(['cp', 'mv', 'mkdir', 'rmdir', 'rm', 'chmod', 'chown', 'chgrp', 'ln', 'scp', 'rsync', 'gzip',
  'gunzip', 'touch', 'wget', 'kill', 'useradd', 'usermod', 'passwd', 'umount', 'make']);

function isNever(words) {
  const name = words[0].toLowerCase();
  return never.has(name) || neverStarts.some(start => name.startsWith(start)) ||
    (words.length > 1 && neverPairs.has(name + ' ' + words[1])) ||
    (words.length > 2 && neverPairs.has(name + ' ' + words[1] + ' ' + words[2]));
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
  const segments = text.split('|').map(part => part.trim());
  if (segments.some(part => part === '')) return 'has an empty side of a pipe';
  const parts = segments.map(part => part.split(' '));
  if (parts.some(isNever)) return 'names a command that is never registered';
  if (neverForms.some(form => form.test(text) || form.test(text.trim()))) return 'forces or widens a destructive action';
  const name = cmd.toLowerCase();
  const fixed = parts[0].slice(1);
  // expand removes slots from the offered text. Only a lone option can end the entry here.
  if (subcommandFirst.has(name) && fixed[0]?.startsWith('-') &&
      (fixed.length > 1 || entry.slot || segments.length > 1)) {
    return 'has an option before the subcommand';
  }

  // A change entry may run as it stands (make, git pull). When it needs a target, the author
  // ends it before the target with a {slot}; no check can know which commands need one.
  if (kind === 'change') return segments.length > 1 ? 'pipes from a change entry' : null;

  if (writers.has(name)) return 'belongs in a change group';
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
    if (set.pipeFilters !== undefined) {
      const rows = set.pipeFilters;
      if (family !== 'unix' || !Array.isArray(rows) || !rows.every(search.isUnixPipeFilter) ||
          new Set(rows).size !== rows.length) {
        problems.push(family + ': pipeFilters must be unique, approved Unix lookup filters');
      } else {
        data.sets[family].pipeFilters = rows;
      }
    }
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
      // A bare "name " is there to end the name, not to be shown.
      const guard = text.endsWith(' ') && !text.slice(0, -1).includes(' ');
      rows.push({ family, text, shownAt, guard, saved: shownAt ? text.length - shownAt - 1 : 0 });
    }
  }
  return rows;
}

// The same source always gives the same bytes: no time, host or path goes into the script.
function render(data) {
  const banner = '// GENERATED from autosuggest/commands.json. Do not edit: this is not a second dictionary.\n' +
    '// Change the source, then run: node autosuggest/build.cjs\n';
  const head = "(function (root, data) {\n  'use strict';\n  if (typeof module === 'object' && module.exports) {\n" +
    '    module.exports = data;\n  } else {\n    root.SuttyAutosuggestData = data;\n  }\n' +
    "}(typeof window === 'object' ? window : globalThis, ";
  return banner + head + JSON.stringify(data, null, 1) + '));\n';
}

// What is wrong with the committed script, or '' when it is exactly what the source generates.
// A checkout that turned line endings into CRLF is still the same script.
function stale(data) {
  if (!fs.existsSync(assetPath)) return 'sutty-autosuggest-data.js is missing';
  const committed = fs.readFileSync(assetPath, 'utf8').replace(/\r\n/g, '\n');
  return committed === render(data) ? '' : 'sutty-autosuggest-data.js is not what autosuggest/commands.json generates';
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
      const where = row.shownAt ? `shown at ${JSON.stringify(row.text.slice(0, row.shownAt))}`
        : row.guard ? 'name guard' : 'never shown';
      console.log(`${row.family}\t${JSON.stringify(row.text)}\t${where}\tsaves ${row.saved}`);
    }
    const shown = rows.filter(row => row.shownAt);
    const guards = rows.filter(row => !row.shownAt && row.guard).length;
    console.log(`${rows.length} entries, ${shown.length} shown, ${guards} name guards, ${rows.length - shown.length - guards} never shown, ` +
      `${shown.filter(row => row.saved >= 2).length} save two keys or more`);
  } else if (mode === '--out' && process.argv[3]) {
    fs.mkdirSync(path.dirname(path.resolve(process.argv[3])), { recursive: true });
    fs.writeFileSync(process.argv[3], render(data));
  } else if (mode === '--check') {
    const fault = stale(data);
    if (fault) {
      console.error(`${fault}. Run: node autosuggest/build.cjs`);
      process.exit(1);
    }
  } else if (mode === '') {
    fs.writeFileSync(assetPath, render(data));
  } else {
    console.error('usage: node autosuggest/build.cjs [--check | --report | --out <file>]');
    process.exit(2);
  }
}

module.exports = { compile, report, render, stale, load, sourcePath, assetPath };

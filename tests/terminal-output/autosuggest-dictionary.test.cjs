'use strict';

// R17 (TERM-011) built-in dictionary: source rules, build order and candidate search.
// Nothing here opens a terminal, a browser or a shell. Prompt recognition, drawing and the
// accept key belong to the engine and are not covered.

const assert = require('node:assert/strict');
const fs = require('node:fs');
const { test } = require('node:test');
const build = require('../../autosuggest/build.cjs');
const search = require('../../src/sutty.UI/Assets/Terminal/sutty-autosuggest-search.js');
const vm = require('node:vm');

// The lists the Windows build packages, built here from the same source.
const packaged = build.load().data;

const unix = search.createIndex(packaged, 'unix');
const powershell = search.createIndex(packaged, 'powershell');
const cmd = search.createIndex(packaged, 'cmd');
const suffix = (index, input, previous) => {
  const found = search.suggest(index, input, previous);
  return found ? found.suffix : null;
};

// One unix set with one lookup group, or the groups given.
function source(groups, options = {}) {
  const list = Array.isArray(groups[0]?.commands) ? groups : [{ group: 'test', commands: groups }];
  return { version: 1, sets: [{ name: 'unix', ...options, groups: list }] };
}
const problemsOf = (...args) => build.compile(source(...args)).problems;
const refused = (cmdName, tail, kind) => problemsOf([{ group: 'test', kind, commands: [{ cmd: cmdName, tails: [tail] }] }]).length === 1;

test('the source has no problem and the built page script carries exactly its lists', () => {
  const { data, problems } = build.load();
  assert.deepEqual(problems, []);
  assert.ok(data.sets.unix.lookup.length > 300);
  // As the terminal page loads it: no module system, only a window to attach to.
  const window = {};
  vm.runInNewContext(build.render(data), { window });
  assert.deepEqual(JSON.parse(JSON.stringify(window.SuttyAutosuggestData)), data);
  assert.deepEqual(Object.keys(window), ['SuttyAutosuggestData']);
  // The repository keeps one copy of the list. A generated copy beside the assets would be a second.
  assert.equal(fs.existsSync(require('node:path').join(__dirname, '../../src/sutty.UI/Assets/Terminal/sutty-autosuggest-data.js')), false);
});

test('specification examples: one suffix from two characters, the typed name is kept', () => {
  assert.equal(suffix(unix, 'd'), null);
  assert.equal(suffix(unix, 'df'), ' -h');
  assert.equal(suffix(unix, 'df '), '-h');
  // A user on AIX types -g: only text that continues it may follow, never the Linux option.
  assert.equal(suffix(unix, 'df -g'), ' | grep ');
  assert.equal(suffix(unix, 'df -gx'), null);
  assert.equal(suffix(unix, 'ls'), ' -al');
  assert.equal(suffix(unix, 'lsb'), 'lk');
  assert.equal(suffix(unix, 'kubectl get p'), 'ods');
  assert.equal(suffix(unix, 'zz'), null);
  assert.equal(suffix(unix, ''), null);
  assert.equal(suffix(unix, ' df'), null);
  assert.equal(suffix(unix, 'df\t'), null);
  assert.equal(suffix(unix, 'df\n'), null);
  // A remainder of blanks only is nothing to show.
  assert.equal(suffix(unix, 'grep -rn'), null);
  assert.equal(suffix(unix, 'tail -f'), ' /var/log/messages');
});

test('a suggestion being followed stays; the whole-name rule applies to a fresh search', () => {
  const first = search.suggest(unix, 'wh');
  assert.equal(first.entry, 'whoami');
  assert.equal(search.suggest(unix, 'who', first).entry, 'whoami');
  assert.equal(search.suggest(unix, 'who').entry, 'who -b');
  assert.equal(search.suggest(unix, 'whi', first).entry, 'which ');
  // A previous result that is not in the dictionary is not trusted.
  assert.equal(search.suggest(unix, 'df', { entry: 'df -h; reboot' }).entry, 'df -h');
});

test('order comes from the arrays: group, command, tail, first of equal texts', () => {
  const { data, problems } = build.compile(source([
    { group: 'b', commands: [{ cmd: 'df', tails: ['-h'] }, { cmd: 'lsblk', tails: [''] }, { cmd: 'ls', tails: ['-al'] }] },
    { group: 'a', commands: [{ cmd: 'df', tails: ['-g', '-h'] }] }
  ]));
  assert.deepEqual(problems, []);
  assert.deepEqual(data.sets.unix.lookup, ['df -h', 'lsblk', 'ls -al', 'df -g']);
  const index = search.createIndex(data, 'unix');
  assert.equal(suffix(index, 'ls'), ' -al');
  assert.equal(suffix(index, 'df -'), 'h');
  assert.equal(problemsOf([{ cmd: 'df', tails: ['-h', '-h'] }]).length, 1);
});

test('case: Unix is exact, the local Windows shells are not, typed letters are kept', () => {
  assert.equal(suffix(unix, 'DF'), null);
  assert.equal(suffix(powershell, 'get-ch'), 'ildItem');
  assert.equal(suffix(powershell, 'GET-CH'), 'ildItem');
  assert.equal(suffix(cmd, 'IPCONFIG'), ' /all');
  assert.equal(suffix(cmd, 'netstat -ano '), '| findstr ');
});

test('a slot ends the offered text and fixed text after it is refused', () => {
  const { data } = build.compile(source([{ cmd: 'tail', tails: ['-f {file}'] }, { cmd: 'kubectl', tails: ['{subcommand}', 'get pods'] }]));
  assert.deepEqual(data.sets.unix.lookup, ['tail -f ', 'kubectl ', 'kubectl get pods']);
  for (const tail of ['-f {file} -n 100', '{path} -name {pattern}', '-f {File}', '-f {file', '-f }x{', ' -f', '-f ']) {
    assert.ok(refused('tail', tail), tail);
  }
});

test('catastrophic commands, forced or widened forms and joining syntax are refused in every group', () => {
  const cases = [
    ['rm', '-rf {path}'], ['rm', '{file}'], ['dd', 'if={file}'], ['mkfs.ext4', '{device}'], ['kill', '-9 {pid}'],
    ['shutdown', '-h now'], ['reboot', ''], ['poweroff', ''], ['systemctl', 'reboot'], ['systemctl', 'poweroff'],
    ['killall', '{name}'], ['kubeadm', 'reset'], ['kubectl', 'delete ns {name}'], ['kubectl', 'delete pods --all'],
    ['kubectl', 'delete pod --grace-period=0 {name}'], ['docker', 'system prune'], ['docker', 'rm -f {container}'],
    ['docker', 'compose down -v'], ['git', 'push --force'], ['git', 'push -f'], ['git', 'reset --hard'], ['git', 'clean -fd'],
    ['terraform', 'destroy'], ['terraform', 'apply -auto-approve'], ['virsh', 'destroy {domain}'], ['apt', 'install -y {package}'],
    ['chmod', '-R 777 {path}'], ['crontab', '-r'], ['iptables', '-F'], ['rsync', '-avz --delete {source} {target}'],
    ['aws', 'ec2 terminate-instances --instance-ids {ids}'], ['aws', 's3 rb s3://{bucket}'], ['ceph', 'osd pool delete {pool}'],
    ['ls', '-al; reboot'], ['ls', '-al && reboot'], ['ls', '-al || reboot'], ['cat', 'a > b'], ['cat', '< a'],
    ['echo', '$(reboot)'], ['echo', '`reboot`'], ['echo', '${HOME}'], ['ls', "'a'"], ['ls', '"a"'], ['ls', 'a\\b'],
    ['ls', '-al\nreboot'], ['ls', '-al\treboot'], ['ls', '-al\x1b[A'], ['ls', '한글'], ['ls', '-al  -h'],
    ['ps', '-ef | reboot'], ['ps', '-ef |'], ['Remove-Item', '{path}'], ['Stop-Service', '{name}']
  ];
  for (const [name, tail] of cases) {
    assert.ok(refused(name, tail), `lookup: ${name} ${JSON.stringify(tail)}`);
    assert.ok(refused(name, tail, 'change'), `change: ${name} ${JSON.stringify(tail)}`);
  }
});
test('lookup groups refuse the writing forms of known tools', () => {
  const cases = [
    ['kubectl', 'apply -f {file}'], ['kubectl', '-n qa get pods'], ['kubectl', 'config use-context {name}'],
    ['docker', 'run {image}'], ['docker', '--context prod ps'], ['docker', 'compose up -d'],
    ['systemctl', 'daemon-reload'], ['git', 'push'], ['git', 'branch -D {name}'], ['ip', 'link set {device} down'],
    ['dnf', 'history undo {id}'], ['dnf', 'install {package}'], ['apt', 'upgrade'], ['openstack', 'server delete {server}'],
    ['find', '. -delete'], ['find', '. -name {pattern} -exec'], ['journalctl', '--vacuum-time=1d'], ['dmesg', '-c'],
    ['crontab', '-r'], ['crontab', '-e'], ['rpm', '-e {package}'], ['dpkg', '-i {file}'], ['firewall-cmd', '--reload'],
    ['hostname', '{name}'], ['ifconfig', '{device} down'], ['ulimit', '-n 1024'], ['sysctl', '-w {setting}'],
    ['tar', '-xzvf {archive}'], ['unzip', '{file}'], ['date', '-s {time}'], ['cp', '-r {source} {target}']
  ];
  for (const [name, tail] of cases) assert.ok(refused(name, tail), `${name} ${JSON.stringify(tail)}`);
  for (const [name, tail] of [['kubectl', 'get pods -n {namespace}'], ['openstack', 'server show {server}'], ['tar', '-tzvf {archive}'], ['date', '+%F']]) {
    assert.ok(!refused(name, tail), `${name} ${JSON.stringify(tail)}`);
  }
});

test('a pipe is allowed only from a lookup into a known filter', () => {
  for (const tail of ['-ef | grep {pattern}', '-ef | sort | uniq -c', '-ef | wc -l', 'aux | head -20']) {
    assert.ok(!refused('ps', tail), tail);
  }
  for (const tail of ['-ef | sh', '-ef | xargs kill', '-ef | tee {file}', '-ef | awk {script}', '-ef | sed -i {script}',
    '-ef | sort -o {file}', '-ef | sort --output={file}', '-ef | bash', '-ef | grep {pattern} | sh']) {
    assert.ok(refused('ps', tail), tail);
  }
  assert.ok(refused('tar', '-xzvf {archive} | grep {pattern}', 'change'));
  // The filter list of one shell family does not open another's.
  const windows = { version: 1, sets: [{ name: 'cmd', groups: [{ group: 'c', commands: [{ cmd: 'netstat', tails: ['-ano | grep {port}'] }] }] }] };
  assert.equal(build.compile(windows).problems.length, 1);
});

test('everyday operations go in a change group, with or without a target to wait for', () => {
  const allowed = [['tar', '-xzvf {archive}'], ['systemctl', 'restart {unit}'], ['systemctl', 'daemon-reload'], ['make', ''],
    ['make', 'clean'], ['git', 'pull'], ['kubectl', 'delete pod {name}'], ['kubectl', 'apply -f {file}'], ['kill', '{pid}'],
    ['rm', '-i {file}'], ['dnf', 'install {package}'], ['terraform', 'apply'], ['docker', 'compose up -d'], ['sed', '-i {script} {file}']];
  for (const [name, tail] of allowed) {
    assert.ok(!refused(name, tail, 'change'), `${name} ${JSON.stringify(tail)}`);
    // The same text is not a lookup: it would outrank real lookups there.
    if (name !== 'tar') assert.ok(refused(name, tail), `lookup: ${name} ${JSON.stringify(tail)}`);
  }
  assert.ok(refused('ps', '-ef | grep {pattern}', 'change'));
  assert.equal(problemsOf([
    { group: 'change', kind: 'change', commands: [{ cmd: 'mkdir', tails: ['-p {directory}'] }] },
    { group: 'late', commands: [{ cmd: 'df', tails: ['-h'] }] }
  ]).length, 1);
  assert.equal(problemsOf([{ group: 'x', kind: 'write', commands: [{ cmd: 'df', tails: ['-h'] }] }]).length, 1);
});
test('a change entry is never shown while a lookup continues the same input', () => {
  assert.deepEqual(search.suggest(unix, 'tar'), { entry: 'tar -tzvf ', suffix: ' -tzvf ', change: false });
  assert.deepEqual(search.suggest(unix, 'tar -x'), { entry: 'tar -xzvf ', suffix: 'zvf ', change: true });
  assert.equal(search.suggest(unix, 'ch').entry, 'chage -l ');
  assert.equal(search.suggest(unix, 'chm').entry, 'chmod -R ');
  const lookups = { sets: { unix: { lookup: packaged.sets.unix.lookup, change: [] } } };
  const lookupOnly = search.createIndex(lookups, 'unix');
  for (const text of packaged.sets.unix.change) {
    for (let length = search.minimumInput; length <= text.length; length += 1) {
      const input = text.slice(0, length);
      const found = search.suggest(unix, input);
      // Nothing at all is also fine: a finished name whose own entries have nothing to show.
      if (found && search.suggest(lookupOnly, input)) assert.equal(found.change, false, input);
    }
  }
  // Even when the change entry is the typed name's own and the lookup belongs to a longer name.
  const mixed = search.createIndex({ sets: { unix: { lookup: ['tarsum -c'], change: ['tar -xzvf '] } } }, 'unix');
  assert.equal(search.suggest(mixed, 'tar').entry, 'tarsum -c');
});

test('sudo before a command is passed over, and nothing else is', () => {
  assert.deepEqual(search.suggest(unix, 'sudo df'), { entry: 'df -h', suffix: ' -h', change: false });
  assert.equal(suffix(unix, 'sudo systemctl s'), 'tatus ');
  assert.equal(suffix(unix, 'sudo tar -x'), 'zvf ');
  for (const input of ['su', 'sud', 'sudo', 'sudo ', 'sudo d', 'sudo  df', 'sudo -u root df', 'sudo -i', 'sudo sudo df', 'time df', 'SUDO df']) {
    assert.equal(suffix(unix, input), null, input);
  }
  assert.equal(suffix(powershell, 'sudo ipconfig'), null);
  const off = build.compile(source([{ cmd: 'df', tails: ['-h'] }])).data;
  assert.equal(suffix(search.createIndex(off, 'unix'), 'sudo df'), null);
});

test('every packaged entry is offered text only, and all but the documented one can be reached', () => {
  const rows = build.report(packaged);
  assert.deepEqual(rows.filter(row => !row.shownAt && !row.guard).map(row => row.text), ['df -g']);
  for (const set of Object.values(packaged.sets)) {
    for (const text of set.lookup.concat(set.change)) assert.ok(search.isUsableEntry(text), text);
  }
});

test('a finished command name with nothing more to offer is not run on into another command', () => {
  for (const input of ['vi', 'vim', 'cd', 'mv', 'sudo vi']) assert.equal(suffix(unix, input), null, input);
  assert.equal(search.suggest(unix, 'vir').entry, 'virsh list --all');
  assert.equal(search.suggest(unix, 'mvn').entry, 'mvn -v');
  // A name that has its own entries is continued by them, lookups of any command first.
  assert.equal(search.suggest(unix, 'make').entry, 'make -j ');
});

test('everyday commands outrank nothing but are reachable: lookups first, then operations', () => {
  const expected = {
    'systemctl s': 'systemctl status ', 'systemctl r': 'systemctl restart ', 'sudo systemctl r': 'systemctl restart ',
    'git s': 'git status', 'git c': 'git commit -m ', 'git p': 'git push', 'docker r': 'docker run -it --rm ',
    'kubectl a': 'kubectl api-resources', 'kubectl app': 'kubectl apply -f ', 'terraform p': 'terraform plan',
    'terraform a': 'terraform apply', 'pip i': 'pip install ', 'npm r': 'npm run ', 'aws s3 ': 'aws s3 ls',
    'aws s3 c': 'aws s3 cp ', 'ansible-playbook --c': 'ansible-playbook --check --diff ', 'helm i': 'helm install '
  };
  for (const [input, entry] of Object.entries(expected)) assert.equal(search.suggest(unix, input)?.entry, entry, input);
  assert.equal(search.suggest(unix, 'terraform d'), null);
});

test('database clients are offered as shell commands only', () => {
  assert.equal(search.suggest(unix, 'psq').entry, 'psql -h ');
  assert.equal(search.suggest(unix, 'my').entry, 'mysql -u root -p');
  assert.equal(search.suggest(unix, 'sqlplus').entry, 'sqlplus / as sysdba');
  // Nothing that is typed inside a client is in the dictionary.
  for (const input of ['SELECT', 'select * f', 'show da', 'SHOW TA', 'db.', '\\d']) assert.equal(suffix(unix, input), null, input);
  const texts = packaged.sets.unix.lookup.concat(packaged.sets.unix.change);
  assert.equal(texts.filter(text => /^(select|insert|update|delete|create|drop|alter|use) /i.test(text)).length, 0);
});

test('every tool named for the practical coverage reaches a suffix of its own', () => {
  const tools = ['ls', 'find', 'grep', 'sed', 'cut', 'sort', 'uniq', 'cat', 'head', 'tail', 'less', 'wc', 'diff', 'stat', 'du', 'df', 'ln',
    'cp', 'mkdir', 'touch', 'chmod', 'chown', 'chgrp', 'tar', 'gzip', 'unzip', 'jq', 'env', 'which', 'command', 'ps', 'top', 'htop',
    'free', 'vmstat', 'iostat', 'sar', 'mpstat', 'pidstat', 'lsof', 'strace', 'dmesg', 'journalctl', 'systemctl', 'crontab', 'ulimit',
    'sysctl', 'lsblk', 'blkid', 'findmnt', 'mount', 'lvs', 'vgs', 'pvs', 'multipath', 'mdadm', 'smartctl', 'nvidia-smi', 'ip', 'ss',
    'netstat', 'ping', 'traceroute', 'mtr', 'dig', 'nslookup', 'ethtool', 'tcpdump', 'curl', 'wget', 'nc', 'openssl', 'ssh', 'scp',
    'sftp', 'rsync', 'ssh-keygen', 'ssh-add', 'tmux', 'screen', 'firewall-cmd', 'ufw', 'nft', 'iptables', 'getenforce', 'sestatus',
    'semanage', 'rpm', 'dnf', 'yum', 'nmcli', 'apt', 'apt-cache', 'dpkg', 'snap', 'oslevel', 'lsvg', 'lspv', 'lsfs', 'lsdev', 'lsattr',
    'lslpp', 'lssrc', 'errpt', 'svmon', 'entstat', 'lparstat', 'kubectl', 'helm', 'kustomize', 'oc', 'argocd', 'flux', 'kubeadm',
    'docker', 'podman', 'buildah', 'skopeo', 'nerdctl', 'ctr', 'crictl', 'openstack', 'virsh', 'qemu-img', 'ceph', 'rbd', 'rados',
    'aws', 'az', 'gcloud', 'gsutil', 'oci', 'ansible', 'ansible-playbook', 'ansible-inventory', 'ansible-galaxy', 'ansible-config',
    'ansible-doc', 'ansible-vault', 'terraform', 'tofu', 'packer', 'pulumi', 'vagrant', 'git', 'gh', 'make', 'cmake', 'ninja', 'mvn',
    'gradle', 'dotnet', 'msbuild', 'npm', 'pnpm', 'yarn', 'pip', 'uv', 'poetry', 'python', 'go', 'cargo', 'pre-commit', 'pytest',
    'shellcheck', 'promtool', 'amtool', 'fluent-bit', 'logrotate', 'etcdctl', 'psql', 'mysql', 'redis-cli', 'mongosh', 'sqlplus',
    'sqlite3', 'pg_dump', 'mysqldump', 'kafka-topics', 'kafka-consumer-groups', 'hdfs', 'spark-submit', 'ollama', 'ray', 'mlflow'];
  const shown = new Set(build.report(packaged).filter(row => row.family === 'unix' && row.shownAt).map(row => row.text.split(' ')[0]));
  assert.deepEqual(tools.filter(tool => !shown.has(tool)), []);
});

test('damaged data never throws and never offers a bad row', () => {
  for (const data of [undefined, null, 7, 'x', [], {}, { sets: null }, { sets: { unix: 7 } }, { sets: { unix: { lookup: 'df -h' } } }]) {
    const index = search.createIndex(data, 'unix');
    assert.equal(search.suggest(index, 'df'), null);
  }
  const index = search.createIndex({ sets: { unix: { lookup: ['df -h; reboot', 'df -h\nreboot', 'df -h | sh || x', 7, null, 'd',
    ' df -h', 'df  -h', 'df $(reboot)', 'df -h'.padEnd(201, 'x'), 'df -h'], change: {} } } }, 'unix');
  assert.deepEqual(index.lists.map(list => list.map(row => row.text)), [['df -h'], []]);
  assert.equal(search.suggest(null, 'df'), null);
  assert.equal(search.suggest({}, 'df'), null);
  assert.equal(search.suggest(unix, null), null);
  assert.equal(search.suggest(unix, 'df', 'df -h').entry, 'df -h');
  for (const bad of [null, 7, {}, { sets: {} }, { sets: [null, { name: 'zsh' }, { name: 'unix', groups: [null, { group: 'g' }, { group: 'h', commands: [null, { cmd: 'a b', tails: ['x'] }, { cmd: 'df', tails: [] }, { cmd: 'df', tails: [7] }] }] }] }]) {
    assert.ok(build.compile(bad).problems.length > 0);
  }
});

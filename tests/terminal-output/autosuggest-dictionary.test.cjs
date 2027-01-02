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

// The committed script the Windows package ships. It is generated; the source is commands.json.
const packaged = require('../../src/sutty.UI/Assets/Terminal/sutty-autosuggest-data.js');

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

test('the source has no problem and the committed script is exactly what it generates', () => {
  const { data, problems } = build.load();
  assert.deepEqual(problems, []);
  assert.ok(data.sets.unix.lookup.length > 300);
  assert.equal(build.stale(data), '');
  assert.deepEqual(packaged, data);
  // Generation is deterministic: nothing but the source goes in.
  assert.equal(build.render(data), build.render(build.load().data));
  assert.match(build.render(data), /^\/\/ GENERATED from autosuggest\/commands\.json\. Do not edit/);
  // A hand edit or an old script is caught, whatever the change.
  const other = JSON.parse(JSON.stringify(data));
  other.sets.unix.lookup.push('uptime -p');
  assert.match(build.stale(other), /not what autosuggest\/commands\.json generates/);
  // As the terminal page loads it: no module system, only a window to attach to.
  const window = {};
  vm.runInNewContext(fs.readFileSync(build.assetPath, 'utf8'), { window });
  assert.deepEqual(Object.keys(window), ['SuttyAutosuggestData']);
  assert.deepEqual(JSON.parse(JSON.stringify(window.SuttyAutosuggestData)), data);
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

test('short Unix forms lead, with longer options still available on continued input', () => {
  for (const [prefix, short, extra] of [
    ['git l', 'git log --oneline', '-20'],
    ['mp', 'mpstat -P ALL', '1 3']
  ]) {
    const first = search.suggest(unix, prefix);
    assert.equal(first.entry, short);
    assert.equal(suffix(unix, short + ' ', first), extra);
    assert.equal(suffix(unix, short + ' ' + extra), null);
  }
  assert.equal(suffix(unix, 'jo'), 'urnalctl -u ');
  assert.equal(suffix(unix, 'journalctl -n'), ' 100');
  assert.equal(suffix(unix, 'journalctl -n 100'), null);
});

test('a suggestion being followed stays, until the input is a finished command name (P01)', () => {
  const first = search.suggest(unix, 'wh');
  assert.equal(first.entry, 'whoami');
  assert.equal(search.suggest(unix, 'who', first).entry, 'who -b');
  assert.equal(search.suggest(unix, 'whoa', first).entry, 'whoami');
  assert.equal(search.suggest(unix, 'whi', first).entry, 'which ');
  const docker = search.suggest(unix, 'docker p');
  assert.equal(docker.entry, 'docker ps');
  assert.equal(search.suggest(unix, 'docker pu').entry, 'docker pull ');
  // Following along keeps what is shown, even where a fresh search would pick something else.
  const kept = search.createIndex({ sets: { unix: { lookup: ['abc one', 'abd two'], change: [] } } }, 'unix');
  assert.equal(search.suggest(kept, 'ab', { entry: 'abd two' }).entry, 'abd two');
  assert.equal(search.suggest(kept, 'ab').entry, 'abc one');
  // A previous result that is not in the dictionary is not trusted.
  assert.equal(search.suggest(unix, 'ps -', { entry: 'ps -ef; reboot' }).entry, 'ps -ef');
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

for (const kind of [undefined, 'change']) {
  test('leading options cannot hide a subcommand or a slot in ' + (kind || 'lookup'), () => {
    // Synthetic dictionary rows only. Check both the diagnostic and the generated lists.
    const cases = [
      ['systemctl', '--no-pager reboot'], ['systemctl', '--no-pager poweroff'],
      ['systemctl', '--no-pager suspend'], ['systemctl', '--no-pager {unit}'],
      ['virsh', '--quiet shutdown {guest}'], ['openstack', '--debug server reboot {name}'],
      ['aws', '--profile demo ec2 stop-instances'], ['az', '--debug vm stop'],
      ['git', '--no-pager reset --hard'], ['gcloud', '--quiet compute instances stop {name}'],
      ['oci', '--debug compute instance terminate'], ['vagrant', '--debug halt'], ['nova', '--debug reboot'],
      ['kubeadm', '--v=1 reset'], ['nft', '-n flush ruleset'], ['ufw', '--dry-run reset'],
      ['ceph', '-s osd purge'], ['kubectl', '--context demo delete ns {name}'],
      ['oc', '--context=demo delete node {name}'], ['docker', '--debug rm -f {container}'],
      ['podman', '--debug compose down -v'], ['nerdctl', '--debug rmi -f {image}'],
      ['buildah', '--debug {subcommand}'], ['crictl', '-D {subcommand}'],
      ['hdfs', '--config demo dfs -ls {path}'], ['hadoop', '--config demo fs -ls {path}'],
      ['terraform', '-chdir=demo refresh'], ['tofu', '-chdir=demo state rm {name}']
    ];
    const commands = cases.map(([cmd, tail]) => ({ cmd, tails: [tail] }));
    const { data, problems } = build.compile(source([{ group: 'test', kind, commands }]));
    assert.deepEqual(data.sets.unix.lookup, []);
    assert.deepEqual(data.sets.unix.change, []);
    assert.equal(problems.length, cases.length);
    for (const problem of problems) assert.match(problem, /option before the subcommand/);
  });
}

test('standalone options, name guards, ordinary lookups and targeted service operations keep their rules', () => {
  const { data, problems } = build.compile(source([
    { group: 'read', commands: [
      { cmd: 'aws', tails: ['--version'] }, { cmd: 'oci', tails: ['--version'] },
      { cmd: 'ceph', tails: ['-s'] }, { cmd: 'df', tails: ['-h'] }, { cmd: 'last', tails: ['-x reboot'] },
      { cmd: 'virsh', tails: ['list --all'] }, { cmd: 'openstack', tails: ['server list'] },
      { cmd: 'kubectl', tails: ['{subcommand}', 'get pods -o wide'] }
    ] },
    { group: 'operations', kind: 'change', commands: [{ cmd: 'systemctl', tails: ['restart {unit}'] }] }
  ]));
  assert.deepEqual(problems, []);
  assert.deepEqual(data.sets.unix.lookup, ['aws --version', 'oci --version', 'ceph -s', 'df -h', 'last -x reboot',
    'virsh list --all', 'openstack server list', 'kubectl ', 'kubectl get pods -o wide']);
  assert.deepEqual(data.sets.unix.change, ['systemctl restart ']);
  assert.ok(refused('systemctl', 'restart {unit}'));
  for (const kind of [undefined, 'change']) assert.ok(refused('aws', '--force', kind));
});

test('catastrophic commands, forced or widened forms and joining syntax are refused in every group', () => {
  const cases = [
    ['rm', '-rf {path}'], ['rm', '{file}'], ['dd', 'if={file}'], ['mkfs.ext4', '{device}'], ['kill', '-9 {pid}'],
    ['shutdown', '-h now'], ['reboot', ''], ['poweroff', ''], ['systemctl', 'reboot'], ['systemctl', 'poweroff'],
    ['killall', '{name}'], ['kubeadm', 'reset'], ['kubectl', 'delete ns {name}'], ['kubectl', 'delete pods --all'],
    ['kubectl', 'delete pod --grace-period=0 {name}'],
    // A whole server or VM going down, restarting or being re-imaged, with or without a target.
    ['openstack', 'server stop {server}'], ['openstack', 'server reboot {server}'], ['openstack', 'server rebuild {server}'],
    ['openstack', 'server migrate {server}'], ['openstack', 'server resize --flavor {flavor} {server}'],
    ['terraform', 'refresh'], ['tofu', 'refresh'],
    ['virsh', 'shutdown {domain}'], ['virsh', 'reboot {domain}'], ['aws', 'ec2 stop-instances --instance-ids {ids}'],
    ['aws', 'ec2 reboot-instances --instance-ids {ids}'], ['az', 'vm stop -g {group}'], ['az', 'vm restart -g {group}'],
    ['az', 'vm deallocate -g {group}'], ['gcloud', 'compute instances stop {instance}'], ['gcloud', 'compute instances reset {instance}'],
    ['vagrant', 'halt'], ['vagrant', 'reload'], ['openstack', 'server pause {server}'], ['openstack', 'server suspend {server}'],
    ['openstack', 'server delete {server}'], ['virsh', 'suspend {domain}'], ['virsh', 'reset {domain}'],
    ['aws', 'ec2 terminate-instances --instance-ids {ids}'], ['az', 'vm delete -g {group}'], ['gcloud', 'compute instances delete {instance}'], ['docker', 'system prune'], ['docker', 'rm -f {container}'],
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
  // Any number of pipes, as long as each leads into a filter.
  for (const tail of ['-ef | grep {pattern}', '-ef | sort | uniq -c', '-ef | wc -l', 'aux | head -20',
    '-ef | sort | uniq -c | head -20', '-eo comm | sort | uniq -c | sort -rn | head -20 | wc -l']) {
    assert.ok(!refused('ps', tail), tail);
  }
  // A long registered pipeline is eligible on a wide terminal. The renderer decides what fits.
  const long = '-ef' + ' | sort'.repeat(28);
  const built = build.compile(source([{ cmd: 'ps', tails: [long] }]));
  assert.deepEqual(built.problems, []);
  assert.equal(suffix(search.createIndex(built.data, 'unix'), 'ps '), long);
  assert.ok(refused('ps', long + ' | sh'));
  // A chained entry is registered, generated and offered like any other.
  assert.ok(packaged.sets.unix.lookup.includes('ps -eo comm | sort | uniq -c | sort -rn | head -20'));
  assert.equal(suffix(unix, 'ps -eo c'), 'omm | sort | uniq -c | sort -rn | head -20');
  assert.equal(suffix(unix, 'ps -eo comm | sort | uniq -c | so'), 'rt -rn | head -20');
  assert.equal(suffix(powershell, 'get-process |'), ' Sort-Object CPU -Descending | Select-Object -First 10');
  for (const tail of ['-ef | sh', '-ef | xargs kill', '-ef | tee {file}', '-ef | awk {script}', '-ef | sed -i {script}',
    '-ef | sort -o {file}', '-ef | sort --output={file}', '-ef | bash', '-ef | grep {pattern} | sh']) {
    assert.ok(refused('ps', tail), tail);
  }
  assert.ok(refused('tar', '-xzvf {archive} | grep {pattern}', 'change'));
  // The filter list of one shell family does not open another's.
  const windows = { version: 1, sets: [{ name: 'cmd', groups: [{ group: 'c', commands: [{ cmd: 'netstat', tails: ['-ano | grep {port}'] }] }] }] };
  assert.equal(build.compile(windows).problems.length, 1);
});

test('whole lines lead, then only a registered last Unix filter from two characters', () => {
  assert.equal(suffix(unix, 'ps -ef | gr'), 'ep ');
  assert.equal(suffix(unix, 'ps -eo comm | so'), 'rt | uniq -c | sort -rn | head -20');
  const line = 'ps -ef | grep nginx | ';
  for (const [tail, entry] of [
    ['gr', 'grep '], ['so', 'sort -rn'], ['un', 'uniq -c'],
    ['wc', 'wc -l'], ['he', 'head -20'], ['ta', 'tail -50']
  ]) {
    assert.deepEqual(search.suggest(unix, line + tail), { entry, suffix: entry.slice(2), change: false });
    assert.equal(suffix(unix, line + entry), null);
    assert.equal(suffix(unix, line + tail[0]), null);
    assert.equal(suffix(powershell, line + tail), null);
    assert.equal(suffix(cmd, line + tail), null);
  }
  assert.equal(suffix(unix, 'sudo ' + line + 'sort | un'), 'iq -c');
  assert.equal(suffix(unix, 'ps aux' + '|sort'.repeat(30) + '|  ta'), 'il -50');
  assert.equal(suffix(unix, line + 'sort -'), 'rn');
  for (const tail of ['', ' ', 'gr ', 'grep', 'GRe', 'sort -o', 'sort  ', 'rm', 'less', 'sh']) {
    assert.equal(suffix(unix, line + tail), null, tail);
  }
  for (const before of ['|', 'ps ||', 'ps |  |', 'ps &', 'ps ;', 'ps >x', 'ps <x', 'ps \\', "grep 'a|b'",
    'grep "a|b"', 'echo $(ps)', 'echo `ps', 'ps #', 'ps\n', 'ps\t',
    'sudo -u root ps', 'sudo  ps', 'sudo sudo ps']) {
    assert.equal(suffix(unix, before + ' | gr'), null, before);
  }
});

test('standalone filters are opt-in and validated at build and page load', () => {
  const input = 'ps aux | so';
  const from = filters => search.createIndex({ sets: { unix: { pipeFilters: filters } } }, 'unix');
  assert.equal(suffix(from(['sort -rn']), input), 'rt -rn');
  assert.equal(suffix(from(['grep ']), input), null);
  for (const rows of [null, 'sort -rn', [42], ['sort -o file'], ['sort -rn | sh'], ['sort --output=x'],
    ['sort -rn\n'], ['sort -rn;'], ['sh'], ['tail -f'], ['grep']]) {
    assert.ok(problemsOf([], { pipeFilters: rows }).length);
    assert.equal(suffix(from(rows), input), null);
  }
  assert.ok(problemsOf([], { pipeFilters: ['wc -l', 'wc -l'] }).length);
  assert.ok(problemsOf([], { name: 'cmd', pipeFilters: ['sort -rn'] }).length);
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
      // A finished name is the one exception: its own entries come before any other command's (P01).
      if (found && !unix.names.has(input) && search.suggest(lookupOnly, input)) assert.equal(found.change, false, input);
    }
  }
  // P01 comes first: a finished name keeps to its own entries, lookups before changes among them.
  const mixed = search.createIndex({ sets: { unix: { lookup: ['tarsum -c'], change: ['tar -xzvf '] } } }, 'unix');
  assert.equal(search.suggest(mixed, 'tar').entry, 'tar -xzvf ');
  assert.equal(search.suggest(mixed, 'ta').entry, 'tarsum -c');
  assert.equal(search.suggest(unix, 'tar').entry, 'tar -tzvf ');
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

test('P01: a finished command name keeps to its own entries, or to nothing', () => {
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
  assert.equal(search.suggest(unix, 'terraform ref'), null);
  assert.equal(search.suggest(unix, 'terraform apply -r').entry, 'terraform apply -refresh-only');
});

test('operations leave project paths, remotes and values to the user', () => {
  for (const [input, entry] of [['pip install -', 'pip install -r '], ['cmake --b', 'cmake --build '],
    ['git push -', 'git push -u '], ['git reset', 'git reset --soft '], ['python -m v', 'python -m venv '],
    ['ansible-galaxy ins', 'ansible-galaxy install -r ']]) {
    assert.equal(search.suggest(unix, input)?.entry, entry, input);
  }
  for (const input of ['git push o', 'chmod -R 7', 'python manage.', 'pip install -r r']) {
    assert.equal(search.suggest(unix, input), null, input);
  }
});

test('no server or VM power command is offered, while services and starts still are', () => {
  for (const input of ['openstack server rebo', 'openstack server sto', 'openstack server rebu', 'openstack server resi', 'sudo openstack server resi',
    'openstack server pa', 'openstack server su',
    'openstack server de', 'virsh su', 'vagrant su', 'aws ec2 rebo', 'aws ec2 sto',
    'aws ec2 term', 'az vm sto', 'az vm res', 'az vm dea', 'gcloud compute instances sto', 'virsh shu', 'virsh reb', 'vagrant ha',
    'shut', 'rebo', 'powero', 'systemctl reb', 'systemctl pow']) {
    assert.equal(search.suggest(unix, input), null, input);
  }
  const texts = packaged.sets.unix.lookup.concat(packaged.sets.unix.change);
  assert.deepEqual(texts.filter(text => /\b(shutdown|reboot|poweroff|halt|deallocate|rebuild|stop-instances|reboot-instances)\b/.test(text) &&
    !/^last reboot$/.test(text)), []);
  const expected = { 'systemctl res': 'systemctl restart ', 'openstack server sta': 'openstack server start ',
    'aws ec2 sta': 'aws ec2 start-instances --instance-ids ', 'az vm sta': 'az vm start -g ', 'virsh sta': 'virsh start ',
    'openstack server mi': 'openstack server migrate --live-migration ', 'openstack server resu': 'openstack server resume ',
    'docker res': 'docker restart ', 'kubectl rollout r': 'kubectl rollout restart deploy/', 'last r': 'last reboot' };
  for (const [input, entry] of Object.entries(expected)) assert.equal(search.suggest(unix, input)?.entry, entry, input);
});

test('database clients: connection options from the shell, and the approved Redis one-shot lookups', () => {
  assert.equal(search.suggest(unix, 'psq').entry, 'psql -h ');
  assert.equal(search.suggest(unix, 'psql --u').entry, 'psql --username=');
  assert.equal(search.suggest(unix, 'my').entry, 'mysql -p -u ');
  assert.equal(search.suggest(unix, 'mysql --h').entry, 'mysql --host=');
  assert.equal(search.suggest(unix, 'sqlplus').entry, 'sqlplus /nolog');
  const texts = packaged.sets.unix.lookup.concat(packaged.sets.unix.change);
  // No account is chosen for the user, and nothing typed inside a client is in the dictionary.
  assert.deepEqual(texts.filter(text => /^(psql|mysql|mysqldump|pg_dump|sqlplus|mongosh) .*\b(root|postgres|sysdba|admin)\b/i.test(text)), []);
  for (const input of ['SELECT', 'select * f', 'show da', 'SHOW TA', 'db.', '\\d']) assert.equal(suffix(unix, input), null, input);
  assert.equal(texts.filter(text => /^(select|insert|update|delete|create|drop|alter|use) /i.test(text)).length, 0);
  // Redis from the OS shell: one-shot lookups, ranked as lookups. Nothing that writes or flushes.
  for (const [input, entry] of [['redis-cli p', 'redis-cli ping'], ['redis-cli i', 'redis-cli info'], ['redis-cli d', 'redis-cli dbsize'],
    ['redis-cli info r', 'redis-cli info replication'], ['redis-cli info m', 'redis-cli info memory']]) {
    assert.deepEqual(search.suggest(unix, input), { entry, suffix: entry.slice(input.length), change: false }, input);
  }
  assert.deepEqual(texts.filter(text => /^redis-cli .*\b(flush|set|del|config set|shutdown|debug)/i.test(text)), []);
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
    'sqlite3', 'pg_dump', 'mysqldump', 'pwd', 'yq', 'kafka-topics', 'kafka-consumer-groups', 'hdfs', 'spark-submit', 'ollama', 'ray', 'mlflow'];
  const shown = new Set(build.report(packaged).filter(row => row.family === 'unix' && row.shownAt).map(row => row.text.split(' ')[0]));
  assert.deepEqual(tools.filter(tool => !shown.has(tool)), []);
});

test('damaged data never throws and never offers a bad row', () => {
  for (const data of [undefined, null, 7, 'x', [], {}, { sets: null }, { sets: { unix: 7 } }, { sets: { unix: { lookup: 'df -h' } } }]) {
    const index = search.createIndex(data, 'unix');
    assert.equal(search.suggest(index, 'df'), null);
  }
  const index = search.createIndex({ sets: { unix: { lookup: ['df -h; reboot', 'df -h\nreboot', 'df -h | sh || x', 'df -h | sh',
    'df -h | grep x | sh', 'df -h |', 'df -h | | head', 7, null, 'd',
    ' df -h', 'df  -h', 'df $(reboot)', 'df -h'], change: {} } } }, 'unix');
  assert.deepEqual(index.lists.map(list => list.map(row => row.text)), [['df -h'], []]);
  assert.ok(search.isUsableEntry('df -h | grep x | sort | head -3'));
  assert.equal(search.suggest(null, 'df'), null);
  assert.equal(search.suggest({}, 'df'), null);
  assert.equal(search.suggest(unix, null), null);
  assert.equal(search.suggest(unix, 'df', 'df -h').entry, 'df -h');
  for (const bad of [null, 7, {}, { sets: {} }, { sets: [null, { name: 'zsh' }, { name: 'unix', groups: [null, { group: 'g' }, { group: 'h', commands: [null, { cmd: 'a b', tails: ['x'] }, { cmd: 'df', tails: [] }, { cmd: 'df', tails: [7] }] }] }] }]) {
    assert.ok(build.compile(bad).problems.length > 0);
  }
});

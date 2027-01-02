(function (root, factory) {
  'use strict';
  if (typeof module === 'object' && module.exports) {
    module.exports = factory();
  } else {
    root.SuttyAutosuggestSearch = factory();
  }
}(typeof window === 'object' ? window : globalThis, function () {
  'use strict';

  // R17 (TERM-011) candidate search over the built-in dictionary. It only answers "which one
  // registered text continues this input"; it does not read the screen, draw or send anything.
  // The lists come from autosuggest/commands.json through autosuggest/build.cjs, already in rank
  // order, so the search is one pass over the registered strings. No tree, cache or storage.

  const minimumInput = 2;
  const printable = /^[\x20-\x7e]+$/;
  // What joins, redirects or substitutes commands. The build refuses such a row; a row that
  // still arrives here (a damaged or hand-edited data file) is dropped instead of being offered.
  const unsafe = /[;&<>`\\'"]|\$[({]|\|\|/;

  // Every command a pipe may lead into, for any shell. Each built row was checked against its own
  // shell's list; this is the page's floor, so a damaged row such as "df -h | sh" is not offered.
  const pipeFilters = new Set(['grep', 'head', 'tail', 'sort', 'uniq', 'wc', 'less', 'more', 'findstr', 'find',
    'select-string', 'sort-object', 'select-object', 'measure-object', 'format-table', 'format-list']);

  // Validate the entire filter, including its arguments, at build time and on load.
  // The dictionary determines which of these reviewed forms are actually available.
  function isUnixPipeFilter(text) {
    return typeof text === 'string' && /^(?:grep |sort -rn|uniq -c|wc -l|head -20|tail -50)$/.test(text);
  }

  function isUsableEntry(text) {
    if (typeof text !== 'string' || text.length < minimumInput ||
        !printable.test(text) || unsafe.test(text) || text[0] === ' ' || text.includes('  ')) return false;
    // Pipes may follow one another without limit; what follows each must be a filter.
    return text.split('|').slice(1).every(part => pipeFilters.has(part.trim().split(' ')[0].toLowerCase()));
  }

  // data: the object in sutty-autosuggest-data.js. name: 'unix', 'powershell' or 'cmd'.
  // An unknown set or broken data gives an index that never suggests. This never throws.
  function createIndex(data, name) {
    const set = data && typeof data === 'object' && data.sets && typeof data.sets === 'object'
      ? data.sets[name]
      : null;
    const ignoreCase = !!set && set.ignoreCase === true;
    const fold = ignoreCase ? text => text.toLowerCase() : text => text;
    const known = new Set();
    const list = rows => (Array.isArray(rows) ? rows : []).filter(isUsableEntry).map(text => {
      const key = fold(text);
      // The first of two equal texts keeps its place. The second can never be reached.
      if (known.has(key)) return null;
      known.add(key);
      return { text, key, name: key.split(' ')[0] };
    }).filter(Boolean);
    // Lookups are searched to the end before any change entry is considered, so a text that
    // changes something is never the answer while a lookup also continues the input.
    const lists = [list(set && set.lookup), list(set && set.change)];
    const names = new Set(lists.flat().map(row => row.name));
    const filters = name === 'unix' && Array.isArray(set?.pipeFilters)
      ? set.pipeFilters.filter(isUnixPipeFilter) : [];
    return { ignoreCase, fold, known, lists, names, filters, sudo: !!set && set.sudo === true };
  }

  // Only complete the last filter. Never put the user's pipeline into the candidate.
  function suggestFilter(index, typed) {
    if (!index.filters?.length || !typed.includes('|') || unsafe.test(typed) ||
        /[(){}$#]/.test(typed) || /^sudo(?: |$)/.test(typed)) return null;
    const stages = typed.split('|');
    const tail = stages.pop().trimStart();
    if (tail.length < minimumInput || stages.some(stage => !stage.trim())) return null;
    const entry = index.filters.find(text => text.startsWith(tail));
    const suffix = entry?.slice(tail.length);
    return suffix?.trim() ? { entry, suffix, change: false } : null;
  }

  // input: what is on the input line after the prompt, exactly as shown.
  // previous: the result shown for the shorter input, if any. While it still continues the
  // input it stays, so typing along a suggestion never swaps it for another one. Only a finished
  // command name (P01) comes before it.
  // Returns { entry, suffix, change } or null. suffix is the only text an accept may send.
  function suggest(index, input, previous) {
    if (!index || !Array.isArray(index.lists) || typeof input !== 'string' || !printable.test(input)) return null;
    let typed = input;
    if (index.sudo) {
      // "sudo <command>" only: the rest is searched as if it began the line. An option after
      // sudo ("sudo -u name", "sudo -i") or a second space means another form and is left alone.
      const lead = /^sudo (?=[^\s-])/.exec(input);
      if (lead) typed = input.slice(lead[0].length);
    }
    if (typed.length < minimumInput || typed[0] === ' ') return null;
    const key = index.fold(typed);
    const rest = text => text.slice(typed.length);
    // An empty or blank remainder is nothing to show: the entry is skipped, not the search.
    const continues = row => row.key.startsWith(key) && rest(row.text).trim() !== '';

    // P01: the input is a registered command's whole name. Only that command's own entries may
    // follow, lookups first, even when a suggestion for a longer name was on display ("wh" showed
    // "whoami"; "who" now offers "who -b"). With nothing of its own to show ("vi", "cd", "mv"),
    // nothing is shown: a finished name is never run on into another command.
    if (index.names && index.names.has(key)) {
      for (let at = 0; at < index.lists.length; at += 1) {
        const own = index.lists[at].find(row => row.name === key && continues(row));
        if (own) return { entry: own.text, suffix: rest(own.text), change: at === 1 };
      }
      return null;
    }
    if (previous && typeof previous.entry === 'string') {
      const kept = { text: previous.entry, key: index.fold(previous.entry) };
      if (index.known.has(kept.key) && continues(kept)) {
        return { entry: kept.text, suffix: rest(kept.text), change: previous.change === true };
      }
    }
    for (let at = 0; at < index.lists.length; at += 1) {
      const found = index.lists[at].find(continues);
      if (found) return { entry: found.text, suffix: rest(found.text), change: at === 1 };
    }
    return suggestFilter(index, typed);
  }

  return { createIndex, suggest, isUsableEntry, isUnixPipeFilter, minimumInput };
}));

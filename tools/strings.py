"""Keeps the language files in step with the code.

  python tools/strings.py          update lang/_template.json and add new texts to every translation
  python tools/strings.py --check  change nothing; fail if something is wrong (used by GitHub)
"""
import glob, json, os, re, sys
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LIT = r'"((?:\\.|[^"\\])*)"'
UNITS = ["{0} days", "{0} hours", "{0} minutes", "{0} seconds"]


def unescape(s):
    return re.sub(r'\\(.)', lambda m: {'n': '\n', 't': '\t', 'r': '\r'}.get(m[1], m[1]), s)


def collect():
    keys, errors = {}, []
    for f in sorted(glob.glob(ROOT + '/src/*.cs')):
        if f.endswith('Lang.cs'): continue
        src = open(f, encoding='utf-8-sig').read()
        for m in re.finditer(r'\bL\.([TKN])\(', src):
            rest = src[m.end():]
            lit = re.match(r'\s*' + LIT, rest) if m[1] != 'N' else re.match(r'[^"]*?,\s*' + LIT + r',\s*' + LIT, rest)
            if not lit:
                if re.match(r'(p|x|i|now)\.(Name|Phrase)\)', rest): continue     # marked with L.K where it is defined
                errors.append('%s:%d: L.%s needs a plain text' % (os.path.basename(f), src[:m.start()].count('\n') + 1, m[1]))
            elif m[1] == 'N': keys[unescape(lit[2])] = ['', '']
            else: keys.setdefault(unescape(lit[1]), '')
    for e in ET.parse(ROOT + '/src/main.xaml').iter():
        for k, v in e.attrib.items():
            if (k in ('Text', 'Content', 'ToolTip') or (k == 'Tag' and e.tag.endswith('}TextBox'))) and v and v[0] != '{': keys.setdefault(v, '')
    return dict(sorted(keys.items(), key=lambda k: (k[0].lower(), k[0]))), errors


def dump(d): return json.dumps(d, ensure_ascii=False, indent=2) + '\n'


def holes(s): return sorted(set(re.findall(r'\{\d\}', s)))


def main():
    check = '--check' in sys.argv
    keys, errors = collect()
    template = dump({'language': '', 'translators': '', 'strings': keys})
    path = ROOT + '/lang/_template.json'
    if check:
        if open(path, encoding='utf-8').read() != template: errors.append('lang/_template.json is out of date. Run: python tools/strings.py')
    else: open(path, 'w', encoding='utf-8', newline='\n').write(template)
    for f in sorted(glob.glob(ROOT + '/lang/*.json')):
        name = os.path.basename(f)
        if name.startswith('_'): continue
        try: d = json.load(open(f, encoding='utf-8-sig'))
        except ValueError as e: errors.append('%s is not valid JSON: %s' % (name, e)); continue
        s = d.get('strings', {})
        if not re.match(r'^[a-z]{2,3}(-[A-Za-z]{2,4})?\.json$', name): errors.append(name + ': name the file after the language code, like pl.json or pt-BR.json')
        if not d.get('language'): errors.append(name + ': fill in "language" with its own name, like Polski')
        done = 0
        for k, v in s.items():
            if k not in keys: print('%s: no longer used: %r' % (name, k)); continue
            forms = v if isinstance(v, list) else [v]
            if isinstance(v, list) != isinstance(keys[k], list): errors.append('%s: %r needs %s' % (name, k, 'a list of plural forms' if isinstance(keys[k], list) else 'one text')); continue
            if not all(forms):
                if any(forms): errors.append('%s: %r: fill in every plural form' % (name, k))
                continue
            done += 1
            for t in forms:
                wrong = holes(t) != holes(k) and not (isinstance(v, list) and set(holes(k)) - set(holes(t)) <= {'{0}'} and set(holes(t)) <= set(holes(k)))
                if wrong: errors.append('%s: %r must contain %s' % (name, k, ' '.join(holes(k)) or 'no {0}'))
                if k in UNITS and not re.match(r'^\{0\}\s*[^\d\s]+$', t): errors.append('%s: %r has to be {0} and then one word' % (name, k))
        print('%s: %d of %d texts (%d%%)' % (name, done, len(keys), 100 * done // len(keys)))
        if not check:
            d['strings'] = {k: s.get(k, keys[k]) for k in keys}
            open(f, 'w', encoding='utf-8', newline='\n').write(dump(d))
    print('%d texts' % len(keys))
    for e in errors: print('ERROR ' + e)
    return 1 if errors else 0


sys.exit(main())

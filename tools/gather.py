"""Adds the English texts written inline as T("English", "Arabic") in the C# code to tools/en_keys.json."""
import re, json, os

d = json.load(open('tools/en_keys.json', encoding='utf-8'))
pat = re.compile(r'\bT\(\s*"([^"\\]*)"\s*,')
n = 0
for r, ds, fs in os.walk('.'):
    ds[:] = [x for x in ds if x not in ('bin', 'obj', '.git', 'tools')]
    for f in fs:
        if f.endswith('.cs'):
            s = open(os.path.join(r, f), encoding='utf-8-sig').read()
            for m in pat.finditer(s):
                t = m.group(1)
                if t and any(c.isalpha() for c in t) and '{' not in t and t not in d:
                    d[t] = t
                    n += 1
print(n, len(d))
json.dump(d, open('tools/en_keys.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)

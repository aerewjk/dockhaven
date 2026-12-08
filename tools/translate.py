"""Builds Assets/Lang/<code>.json by machine translation (Google Translate web endpoint).
Usage: python tools/translate.py en_keys.json es fr de ...
Translations are a starting point: review and correct them (pull requests welcome)."""
import json, re, sys, time, urllib.parse, urllib.request, os

SEP = "\n@@\n"

def protect(t):
    # {0} placeholders, newlines and Dockhaven must survive
    t = re.sub(r"\{(\d+)\}", lambda m: f"[[{m.group(1)}]]", t)
    return t.replace("\n", " ¶ ")

def restore(t):
    t = re.sub(r"\[\[\s*(\d+)\s*\]\]", lambda m: "{" + m.group(1) + "}", t)
    return t.replace(" ¶ ", "\n").replace("¶", "\n")

def call(text, lang):
    url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=en&tl=%s&dt=t&q=%s" % (lang, urllib.parse.quote(text))
    for attempt in range(4):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"}), timeout=30) as r:
                data = json.load(r)
            return "".join(part[0] for part in data[0])
        except Exception:
            time.sleep(2 + attempt * 3)
    raise RuntimeError("translate failed")

SKIP = {"CultureName", "ClockDateFormat", "DeskNumber", "Percent"}  # technical values, never translated

def translate_all(items, lang):
    keys = [k for k in items if k not in SKIP]
    out = {}
    batch, size = [], 0
    def flush():
        nonlocal batch, size
        if not batch: return
        joined = SEP.join(protect(items[k]) for k in batch)
        parts = [p.strip() for p in re.split(r"\s*@@\s*", call(joined, lang))]
        if len(parts) == len(batch):
            for k, p in zip(batch, parts): out[k] = restore(p)
        else:  # lost alignment: one by one
            for k in batch: out[k] = restore(call(protect(items[k]), lang).strip())
        batch, size = [], 0
    for k in keys:
        if size + len(items[k]) > 3000 or len(batch) >= 40: flush()
        batch.append(k); size += len(items[k]) + 6
    flush()
    return out

if __name__ == "__main__":
    src = json.load(open(sys.argv[1], encoding="utf-8"))
    for lang in sys.argv[2:]:
        res = translate_all(src, lang)
        bad = [k for k, v in res.items() if re.findall(r"\{\d+\}", src[k]) != re.findall(r"\{\d+\}", v)]
        for k in bad: res[k] = ""   # placeholder mismatch: fall back to English at run time
        os.makedirs("Assets/Lang", exist_ok=True)
        json.dump(res, open(f"Assets/Lang/{lang.split(chr(45))[0]}.json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
        print(lang, len(res), "placeholder mismatches:", len(bad), flush=True)

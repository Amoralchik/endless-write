"""Makes work/train.jsonl, work/valid.jsonl and the larger test work/big.tsv from the files in work/raw."""
import bz2, collections, json, random, re, zipfile
from common import HERE, WORK, test_set, words
from typos import habits_of_the_user, spoil

rng, weights = random.Random(7), habits_of_the_user()
key = lambda text: " ".join(words(text))
# Nothing of the handwritten test may be learned.
secret = {key(t) for f in ("test.tsv", "test2.tsv") for _, typed, accepted in test_set(HERE / f) for t in [typed, *accepted]}
fine = lambda text, most=60: 3 <= len(words(text)) <= most and key(text) not in secret and "http" not in text and "\n" not in text

def tatoeba(code, language):
    out, seen = [], set()
    for line in bz2.open(WORK / f"raw/tatoeba/{code}.tsv.bz2", "rt", encoding="utf-8"):
        text = line.rstrip("\n").split("\t")[-1].strip()
        # Tom is in every tenth sentence there.
        if re.search(r"\b(Tom|Mary|Том|Мэри|Мері|Мэрі)", text) and rng.random() > 0.08: continue
        if language == "uk" and re.search("[ыэёъ]", text.lower()): continue
        if language == "ru" and re.search("[іїєґ]", text.lower()): continue
        k = key(text)
        if fine(text, 25) and k not in seen: seen.add(k); out.append(text)
    rng.shuffle(out)
    return out

SLANG = {
    "en": (["lol", "btw", "ngl", "tbh", "hey", "yeah", "omg", "bro"], ["lol", "tho", "imo", "haha", "rn", "😂", "👍", "xd", ":)"]),
    "uk": (["ну", "слухай", "до речі", "ага", "блін", "лол"], ["лол", "ахах", "😂", "👍", "хз", ":)", "імхо"]),
    "ru": (["ну", "слушай", "кстати", "ага", "блин", "лол"], ["лол", "ахах", "😂", "👍", "хз", ":)", "имхо"]),
}
EXTRAS = ["@{n}", "https://{n}.com/{n}", "`{n}_id`", "#{n}"]

def chatty(text, language):
    """The same sentence as people write it in a chat. That is no mistake, so it is on both sides."""
    if rng.random() < 0.55:
        text = text.rstrip(".")
        if not re.match(r"(I\b|I'|[A-ZА-ЯІЇЄҐ]{2})", text) and rng.random() < 0.8: text = text[0].lower() + text[1:]
        first, last = SLANG[language]
        if rng.random() < 0.10: text = f"{rng.choice(first)} {text}"
        if rng.random() < 0.10: text = f"{text} {rng.choice(last)}"
    if rng.random() < 0.05:
        extra = rng.choice(EXTRAS).replace("{n}", rng.choice(["teh", "mike", "dev", "sasha", "kod", "tset"]))
        text = f"{text} {extra}" if rng.random() < 0.6 else f"{extra} {text}"
    return text

def typed(text, language):
    """What the user typed instead. Links, names and code stay."""
    parts = re.split(r"(https?://\S+|@\w+|#\w+|`[^`]*`)", text)
    spots = [i for i in range(0, len(parts), 2) if len(words(parts[i])) > 1]
    if not spots: return None
    i = max(spots, key=lambda i: len(parts[i])); new = spoil(parts[i], language, weights, rng)
    if new is None: return None
    if rng.random() < 0.35: new = re.sub(r",(?= )", "", new)
    if rng.random() < 0.25: new = new.lower()
    parts[i] = new
    return "".join(parts)

def made(pool, language, wrong, clean):
    out = []
    while len(out) < wrong + clean:
        text = pool.pop()
        if rng.random() < 0.2: text = f"{text} {pool.pop()}"
        text = chatty(text, language)
        old = text if len(out) < clean else typed(text, language)
        if old: out.append((language, old, [text]))
    return out

def plain(old, new):
    """Dashes and quotation marks as typed: printing rules are no help in a chat."""
    if "—" not in old: new = new.replace("—", "–" if "–" in old else "-")
    if "«" not in old and '"' in old: new = re.sub("[«»“”]", '"', new)
    if "’" not in old: new = new.replace("’", "'")
    return new

def ua_gec(part):
    z = zipfile.ZipFile(WORK / "raw/uagec/main.zip"); base = f"ua-gec-main/data/gec-only/{part}/"
    names, out = set(z.namelist()), []
    for name in sorted(n for n in names if n.startswith(base + "source-sentences/") and n.endswith(".src.txt")):
        doc = name.split("/")[-1].split(".")[0]; read = lambda n: z.read(n).decode("utf-8").split("\n")
        old = read(name); new = [t for t in (read(f"{base}target-sentences/{doc}.{a}.txt") for a in ("a1", "a2") if f"{base}target-sentences/{doc}.{a}.txt" in names) if len(t) == len(old)]
        for i, text in enumerate(old):
            meant = list(dict.fromkeys(plain(text, t[i].strip()) for t in new if t[i].strip()))
            if meant and fine(text): out.append(("uk", text.strip(), meant))
    rng.shuffle(out)
    return out

def coedit():
    out, seen = [], set()
    for line in open(WORK / "raw/coedit/train.jsonl", encoding="utf-8"):
        one = json.loads(line)
        if one["task"] != "gec": continue
        old, new = one["src"].split(": ", 1)[-1].strip(), one["tgt"].strip()
        if fine(old) and key(new) not in seen: seen.add(key(new)); out.append(("en", old, [new]))
    rng.shuffle(out)
    return out

if __name__ == "__main__":
    changed = lambda rows: [r for r in rows if r[1] not in r[2]]
    same = lambda rows: [r for r in rows if r[2] == [r[1]]]
    pools = {language: tatoeba(code, language) for code, language in (("eng", "en"), ("ukr", "uk"), ("rus", "ru"))}
    english, ukrainian, held = coedit(), ua_gec("train"), ua_gec("test")
    print({k: len(v) for k, v in pools.items()}, "coedit", len(english), "ua-gec", len(changed(ukrainian)), "same", len(same(ukrainian)), "test", len(changed(held)), len(same(held)))

    big = [("en-real", *r[1:]) for r in english[:100]] + [("uk-real", *r[1:]) for r in changed(held)[:75] + same(held)[:25]]
    for language in pools: big += [(f"{language}-typos", *r[1:]) for r in made(pools[language], language, 75, 25)]
    (WORK / "big.tsv").write_text("\n".join("\t".join((g, old, "|".join(new) if old not in new else "=")) for g, old, new in big if "|" not in old + "".join(new) and "\t" not in old + "".join(new)), encoding="utf-8")

    taken = {key(t) for _, old, new in big for t in [old, *new]}
    rows = english[100:5100] + made(pools["en"], "en", 6000, 2300) + changed(ukrainian)[:8000] + same(ukrainian)[:1200] + made(pools["uk"], "uk", 4500, 1300) + made(pools["ru"], "ru", 10000, 2600)
    rows = [r for r in rows if not {key(r[1]), key(r[2][0])} & taken]
    rng.shuffle(rows)
    for name, part in (("valid", rows[:240]), ("train", rows[240:])):
        with open(WORK / f"{name}.jsonl", "w", encoding="utf-8") as f:
            for language, old, new in part: f.write(json.dumps({"language": language, "typed": old, "meant": new[0]}, ensure_ascii=False) + "\n")
    print(len(rows), collections.Counter(r[0] for r in rows), "unchanged", sum(r[1] == r[2][0] for r in rows))
    for r in rows[:24]: print(r[0], "|", r[1][:150], "->", "=" if r[1] == r[2][0] else r[2][0][:150])

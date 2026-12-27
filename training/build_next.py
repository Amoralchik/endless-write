"""Training text for the small model: chats written by Mistral, sentences by people from Tatoeba and UA-GEC, and the
rewritten messages of make.py. Leaves out every text of the tests. Makes work/next-train.jsonl and work/next-valid.jsonl."""
import collections, json, random, zipfile
from common import HERE, WORK, test_set, words
from build_data import tatoeba
from evaluate_next import held, kept_back

rng, norm = random.Random(31), lambda t: " ".join(words(t))
secret = {norm(r["text"]) for r in kept_back()} | {norm(t) for f in (HERE / "test.tsv", HERE / "test2.tsv", WORK / "big.tsv") for _, typed, good in test_set(f) for t in [typed, *good]}
# Parts of the test messages: a sentence of one may be a training text of its own.
pieces = {norm(p) for r in kept_back() for p in r["text"].replace("!", ".").replace("?", ".").split(".") if len(words(p)) >= 5}
seen, rows = set(), []
def add(language, text, source):
    k = norm(text)
    if k in secret or k in pieces or k in seen or len(words(text)) < 2: return
    seen.add(k); rows.append({"language": language, "source": source, "text": text.strip()})

for r in (json.loads(l) for l in open(WORK / "made/chats.jsonl", encoding="utf-8")): add(r["language"], r["text"], "chat")
for r in (json.loads(l) for l in open(WORK / "made/made.jsonl", encoding="utf-8")):
    if r["kind"] == "rewrite" and r["style"] in ("casual", "improve", "fix"): add(r["language"], r["meant"], "rewrite")
for code, language, n in (("eng", "en", 8000), ("ukr", "uk", 14000), ("rus", "ru", 8000)):
    for t in [t for t in tatoeba(code, language) if not held(t)][:n]: add(language, t, "tatoeba")
z = zipfile.ZipFile(WORK / "raw/uagec/main.zip"); base = "ua-gec-main/data/gec-only/train/target-sentences/"
uk = sorted({l.strip() for n in z.namelist() if n.startswith(base) and n.endswith(".a1.txt") for l in z.read(n).decode("utf-8").split("\n") if 4 <= len(words(l)) <= 60})
for t in rng.sample(uk, 12000): add("uk", t, "ua-gec")
rng.shuffle(rows)
for name, part in (("next-valid", rows[:400]), ("next-train", rows[400:])):
    with open(WORK / f"{name}.jsonl", "w", encoding="utf-8") as f:
        for r in part: f.write(json.dumps(r, ensure_ascii=False) + "\n")
print(len(rows), collections.Counter((r["source"], r["language"]) for r in rows))

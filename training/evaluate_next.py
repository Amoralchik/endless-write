"""Measures the small model at its job in the app: the next word, the word that was begun, and the grey autocomplete.
Messages that were kept back are cut at random places, and the model goes on as ghost.blood and predictor.blood let it.
python evaluate_next.py LLAMA_SERVER MODEL.gguf [MODEL.gguf ...]"""
import bz2, collections, concurrent.futures, hashlib, json, zipfile, math, pathlib, random, re, socket, subprocess, sys, time
from common import WORK, words
from evaluate import post

def kept_back():
    """120 messages of each language, chosen once. They must never be trained on."""
    path = WORK / "next-test.jsonl"
    if not path.exists():
        rng = random.Random(21); out, seen = [], set(); rows = [json.loads(l) for l in open(WORK / "made/made.jsonl", encoding="utf-8")]; rng.shuffle(rows)
        for language in ("en", "uk", "ru"):
            n = 0
            for r in rows:
                if n == 120: break
                if r["kind"] != "rewrite" or r["language"] != language or r["style"] not in ("casual", "improve", "fix"): continue
                line = max(r["meant"].split("\n"), key=len).strip()
                if re.search(r"https?://|[@`#]", line) or not 7 <= len(words(line)) <= 45 or line in seen: continue
                seen.add(line); out.append({"language": language, "text": line, "message": r["user"]}); n += 1
        path.write_text("\n".join(json.dumps(o, ensure_ascii=False) for o in out), encoding="utf-8")
    return [json.loads(l) for l in open(path, encoding="utf-8")] + real()

def held(text):
    """Tatoeba sentences that only the test may see."""
    return int(hashlib.md5(" ".join(words(text)).encode()).hexdigest(), 16) % 40 == 0

def real():
    """Text written by people, so that a model is not judged only on what Mistral writes like."""
    path = WORK / "next-real.jsonl"
    if not path.exists():
        rng, out = random.Random(22), []
        fit = lambda t: not re.search(r"https?://|[@`#]", t) and 7 <= len(words(t)) <= 45
        z = zipfile.ZipFile(WORK / "raw/uagec/main.zip"); base = "ua-gec-main/data/gec-only/test/target-sentences/"
        uk = sorted({l.strip() for n in z.namelist() if n.startswith(base) and n.endswith(".a1.txt") for l in z.read(n).decode("utf-8").split("\n") if fit(l.strip())})
        en = sorted({json.loads(l)["tgt"].strip() for l in open(WORK / "raw/coedit/train.jsonl", encoding="utf-8") if json.loads(l)["task"] == "gec" and fit(json.loads(l)["tgt"])})
        ru = sorted({l.rstrip("\n").split("\t")[-1].strip() for l in bz2.open(WORK / "raw/tatoeba/rus.tsv.bz2", "rt", encoding="utf-8") if held(l.rstrip("\n").split("\t")[-1]) and fit(l.rstrip("\n").split("\t")[-1].strip())})
        for language, pool in (("en-real", en), ("uk-real", uk), ("ru-real", ru)): out += [{"language": language, "text": t} for t in rng.sample(pool, 120)]
        path.write_text("\n".join(json.dumps(o, ensure_ascii=False) for o in out), encoding="utf-8")
    return [json.loads(l) for l in open(path, encoding="utf-8")]

def cuts():
    rng = random.Random(5)
    for turn, r in enumerate(kept_back()):
        t = r["text"]; places = [m.start() for m in re.finditer(r" (?=[^\W\d_]{3})", t) if len(words(t[:m.start()])) >= 2]
        for i, at in enumerate(rng.sample(places, min(3, len(places)))): yield r["language"], (0, 2)[(i + turn) % 2], t[:at], t[at:]

def believed(pieces, letters):
    """What ghost.blood would show: whole words, each with a chance of 0.10 and together 0.02. The word begun is free."""
    text, spans = "", []
    for p in pieces: spans.append((len(text), p["logprob"])); text += p["token"]
    good, total = 0, 0.0
    for i, m in enumerate(re.finditer(r",? ?[^\W\d_]+(?:['’-][^\W\d_]+)*", text)):
        if m.start() != good or m.end() == len(text): break
        chance = sum(c for at, c in spans if m.start() <= at < m.end())
        if not (i == 0 and letters):
            total += chance
            if chance < math.log(0.10) or total < math.log(0.02): break
        good = m.end()
    return text[:good]

def speed(server, model):
    """As the app runs it: on the processor, four threads. Milliseconds for the list of next words, and for the grey text."""
    with socket.socket() as s: s.bind(("127.0.0.1", 0)); port = s.getsockname()[1]
    run = subprocess.Popen([server, "-m", model, "--device", "none", "-ngl", "0", "-c", "1024", "-np", "2", "--cache-ram", "0", "-t", "4", "--host", "127.0.0.1", "--port", str(port)], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        for _ in range(240):
            try: post(port, "/health"); break
            except OSError: time.sleep(0.5)
        times = collections.defaultdict(list)
        for r in kept_back()[::30]:
            before = r["text"][:len(r["text"]) // 2].rsplit(" ", 1)[0]
            for name, body in (("words", {"n_predict": 1, "n_probs": 4000, "id_slot": 0}), ("grey", {"n_predict": 14, "n_probs": 1, "grammar": 'root ::= " " [^\\n]*', "id_slot": 1})):
                start = time.perf_counter(); post(port, "/completion", {"prompt": before, "temperature": 0, "cache_prompt": True, **body}); times[name].append(1000 * (time.perf_counter() - start))
        return {k: sorted(v)[len(v) // 2] for k, v in times.items()}
    finally: run.terminate(); run.wait()

def measure(server, model):
    with socket.socket() as s: s.bind(("127.0.0.1", 0)); port = s.getsockname()[1]
    run = subprocess.Popen([server, "-m", model, "-c", "2048", "-np", "4", "-ngl", "99", "--host", "127.0.0.1", "--port", str(port)], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        for _ in range(240):
            try: post(port, "/health"); break
            except OSError: time.sleep(0.5)
        def one(c):
            language, letters, before, rest = c; start = rest[:1 + letters]
            rule = 'root ::= "' + start.replace("\\", "\\\\").replace('"', '\\"') + '" [^\\n]*'
            got = post(port, "/completion", {"prompt": before[-200:], "grammar": rule, "n_predict": 14, "n_probs": 1, "temperature": 0, "cache_prompt": True})
            return c, got.get("completion_probabilities") or []
        with concurrent.futures.ThreadPoolExecutor(4) as pool: done = list(pool.map(one, list(cuts())))
    finally: run.terminate(); run.wait()
    t = collections.defaultdict(collections.Counter)
    for (language, letters, before, rest), pieces in done:
        text = "".join(p["token"] for p in pieces); shown = believed(pieces, letters); first = lambda s: (words(s) or [""])[0]
        real, right = words(rest), 0
        for a, b in zip(words(shown), real):
            if a != b: break
            right += 1
        for key in (language, "all"):
            c = t[key]; c[f"n{letters}"] += 1; c[f"hit{letters}"] += first(text) == real[0]
            c["asked"] += 1; c["shown"] += bool(shown); c["good"] += bool(shown) and right > 0; c["shown words"] += len(words(shown)); c["right words"] += right
            c["saved"] += max(0, len(" ".join(real[:right])) - letters)
    fast = speed(server, model)
    print(f"\n{pathlib.Path(model).stem}: on the processor {fast['words']:.0f} ms for the next words, {fast['grey']:.0f} ms for the grey text\n      next word   after 2 letters   grey text shown   its first word right   its words right   letters saved per 100 pauses")
    for key in ("en", "uk", "ru", "en-real", "uk-real", "ru-real", "all"):
        c = t[key]; print(f"{key:7}  {c['hit0'] / c['n0']:7.1%}   {c['hit2'] / c['n2']:10.1%}   {c['shown'] / c['asked']:14.1%}   {c['good'] / max(1, c['shown']):16.1%}   {c['right words'] / max(1, c['shown words']):15.1%}   {100 * c['saved'] / c['asked']:14.0f}", flush=True)

if __name__ == "__main__":
    for one in sys.argv[2:]: measure(sys.argv[1], one)

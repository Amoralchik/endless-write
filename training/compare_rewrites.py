"""Lets two model files rewrite the messages kept back by mix.py. Counts plain faults, and writes pairs in random order for
judging blind. python compare_rewrites.py LLAMA_SERVER A.gguf B.gguf"""
import collections, concurrent.futures, json, random, re, subprocess, sys, time
from common import WORK, tidy, words
from evaluate import post
from make_checks import right_language
rows = [json.loads(l) for l in open(WORK / "rewrites-test.jsonl", encoding="utf-8")]
def answers(model, port):
    run = subprocess.Popen([sys.argv[1], "-m", model, "-c", "16384", "-np", "4", "-ngl", "99", "--reasoning-budget", "0", "--host", "127.0.0.1", "--port", str(port)], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        for _ in range(240):
            try: post(port, "/health"); break
            except OSError: time.sleep(0.5)
        def one(r):
            c = post(port, "/v1/chat/completions", {"messages": [{"role": "system", "content": r["system"]}, {"role": "user", "content": r["user"]}], "chat_template_kwargs": {"enable_thinking": False}, "max_tokens": 1000, "temperature": 0.2, "seed": 1})["choices"][0]
            return tidy(c["message"]["content"]), c["finish_reason"]
        with concurrent.futures.ThreadPoolExecutor(4) as pool: return list(pool.map(one, rows))
    finally: run.terminate(); run.wait()
got = [answers(m, 58151 + i) for i, m in enumerate(sys.argv[2:4])]
text = lambda r: r["user"].split("\n</text>")[0].removeprefix("<text>\n")
for name, out in zip(sys.argv[2:4], got):
    c = collections.Counter()
    for r, (a, end) in zip(rows, out):
        own = r["style"] == "own"; t = text(r)
        c["empty or endless"] += not a or end == "length"
        c["wrong language"] += not own and not right_language(a, r["language"])
        c["lost link or @name"] += not own and any(k.rstrip(".,!)") not in a for k in re.findall(r"https?://\S+|@\w+", t))
        c["new number"] += not own and r["style"] != "larp" and not set(re.findall(r"\d+", a)) <= set(re.findall(r"\d+", t))
        c["only corrected, not rewritten"] += r["style"] in ("business", "academic", "larp", "own") and len(set(words(a)) ^ set(words(t))) <= 0.25 * len(set(words(t)))
    print(name[-30:], dict(c))
rng = random.Random(time.time()); key = []
with open(WORK / "blind.txt", "w", encoding="utf-8") as f:
    for i, r in enumerate(rows):
        first = rng.random() < 0.5; key.append("AB" if first else "BA"); x, y = (got[0][i][0], got[1][i][0]) if first else (got[1][i][0], got[0][i][0])
        tone = r["system"].rsplit("\n", 1)[-1][-60:] if "Make the tone" in r["system"] else ""
        f.write(f"#{i} {r['language']} {r['style']} {tone}\n" + (f"HOW: {r['system'].split('The instruction:' + chr(10))[-1][:220]}\n" if r["style"] == "own" else "") + f"IN: {text(r)[:420]}\n1: {x[:520]}\n2: {y[:520]}\n\n")
(WORK / "blind-key.json").write_text(json.dumps(key))

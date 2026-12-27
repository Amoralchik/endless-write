"""Second round: mixes the corrections of build_data.py with what make.py had written. python mix.py [NAME ...]
Makes work/mixed.jsonl and work/mixed-valid.jsonl, and keeps some rewrites back in work/rewrites-test.jsonl."""
import collections, json, random, re, sys
from common import HERE, WORK, test_set, words
import prompts

rng = random.Random(11); norm = lambda t: " ".join(words(t)); load = lambda p: [json.loads(l) for l in open(p, encoding="utf-8")]
secret = {norm(t) for f in (HERE / "test.tsv", HERE / "test2.tsv", WORK / "big.tsv") for _, typed, good in test_set(f) for t in [typed, *good]}
made = [r for name in (sys.argv[1:] or ["made"]) for r in load(WORK / f"made/{name}.jsonl")]
grammar = [{**r, "meant": r["meant"].replace("’", "'") if "’" not in r["typed"] else r["meant"]} for r in made if r["kind"] == "grammar" and not {norm(r["typed"]), norm(r["meant"])} & secret]
def typed(answer, asked):
    """Dashes and quotation marks as people type them. In Ukrainian and Russian a dash belongs to the grammar, a short one."""
    if "—" not in asked: answer = re.sub(r"(?<=\w)—(?=\w)", " - ", answer).replace("—", "-")
    for curly, straight in ("’'", "‘'", '“"', '”"'):
        if curly not in asked: answer = answer.replace(curly, straight)
    return answer

rewrites = [{**r, "meant": typed(r["meant"], r["user"])} for r in made if r["kind"] == "rewrite"]; rng.shuffle(rewrites)
kept, rewrites = rewrites[:90], rewrites[90:]
old = [r for r in load(WORK / "train.jsonl") if not {norm(r["typed"]), norm(r["meant"])} & secret]; rng.shuffle(old)
# The correct sentence itself too, now and then, so that correct grammar stays as it is.
rows = old[:20000] + grammar + [{**r, "typed": r["meant"]} for r in grammar if rng.random() < 0.15] + rewrites
# English rewrites by people, under the two styles that mean the same.
near = {"simplification": "simple", "paraphrase": "improve"}; pool = []
for one in load(WORK / "raw/coedit/train.jsonl"):
    if one["task"] in near and ": " in one["src"]:
        text = one["src"].split(": ", 1)[1].strip()
        if 6 <= len(words(text)) <= 60 and text != one["tgt"]: pool.append({"kind": "rewrite", "language": "en", "system": prompts.system(near[one["task"]], "keep"), "user": prompts.user(text), "meant": one["tgt"].strip()})
rows += rng.sample(pool, 1200); rng.shuffle(rows)
for name, part in (("mixed-valid", rows[:240]), ("mixed", rows[240:]), ("rewrites-test", kept)):
    with open(WORK / f"{name}.jsonl", "w", encoding="utf-8") as f:
        for r in part: f.write(json.dumps(r, ensure_ascii=False) + "\n")
print(len(rows), collections.Counter((r.get("kind", "typos"), r["language"]) for r in rows))

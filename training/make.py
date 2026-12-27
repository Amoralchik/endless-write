"""Lets a large model write training examples. Sends nothing of the user: the model invents every message itself, and the
sentences for the grammar mistakes come from Tatoeba.
python make.py --model ID --grammar N --rewrites N --chats N --budget DOLLARS [--out NAME] [--server URL for a local try]
The key is read from work/key.txt, which only this Windows account can decrypt. Goes on where it stopped."""
import argparse, collections, concurrent.futures, json, random, re, subprocess, threading, time, urllib.error, urllib.request
from common import HERE, WORK, edits, messages, test_set, tidy, words
from make_checks import right_language
import prompts

p = argparse.ArgumentParser()
p.add_argument("--model", required=True); p.add_argument("--grammar", type=int, default=0); p.add_argument("--rewrites", type=int, default=0); p.add_argument("--chats", type=int, default=0)
p.add_argument("--budget", type=float, default=1.0); p.add_argument("--out", default="made"); p.add_argument("--server", default="https://openrouter.ai/api/v1"); p.add_argument("--places", type=int, default=16)
a = p.parse_args()
online = a.server.startswith("https://openrouter.ai/")
key = subprocess.run(["powershell", "-NoProfile", "-Command", "$s = Get-Content -LiteralPath $env:KEY_FILE | ConvertTo-SecureString; [Net.NetworkCredential]::new('', $s).Password"],
    env={**__import__("os").environ, "KEY_FILE": str(WORK / "key.txt")}, capture_output=True, text=True, check=True).stdout.strip() if online else ""
folder = WORK / "made"; folder.mkdir(exist_ok=True); path = folder / f"{a.out}.jsonl"
lock, spent, dropped, billed = threading.Lock(), 0.0, collections.Counter(), collections.Counter()
NAMES = {"en": "English", "uk": "Ukrainian", "ru": "Russian"}
norm = lambda t: " ".join(words(t))
secret = {norm(t) for f in ("test.tsv", "test2.tsv") for _, typed, good in test_set(HERE / f) for t in [typed, *good]}
if (WORK / "next-test.jsonl").exists(): secret |= {norm(json.loads(l)["text"]) for l in open(WORK / "next-test.jsonl", encoding="utf-8")}

class Broke(Exception): pass

def ask(system, user, heat=0.9, most=12000):
    global spent
    body = {"model": a.model, "messages": [{"role": "system", "content": system}, {"role": "user", "content": user}], "temperature": heat, "max_tokens": most}
    if online: body |= {"reasoning": {"effort": "low"}, "usage": {"include": True}}
    else: body |= {"chat_template_kwargs": {"enable_thinking": False}}
    for wait in (2, 8, 20, None):
        if spent >= a.budget: raise Broke
        try:
            request = urllib.request.Request(a.server + "/chat/completions", json.dumps(body).encode(), {"Content-Type": "application/json", **({"Authorization": f"Bearer {key}"} if key else {})})
            got = json.load(urllib.request.urlopen(request, timeout=180))
            usage = got.get("usage") or {}
            # With a key of one's own, the maker of the model bills most of it.
            with lock: spent += float(usage.get("cost") or 0) + (float((usage.get("cost_details") or {}).get("upstream_inference_cost") or 0) if usage.get("is_byok") else 0); billed[bool(usage.get("is_byok"))] += 1
            one = got["choices"][0]
            if one.get("finish_reason") == "length": raise ValueError("cut short")
            return tidy(one["message"]["content"] or "")
        except urllib.error.HTTPError as e:
            if e.code in (401, 402, 403): raise SystemExit(f"OpenRouter refused: {e.code}")
            if e.code == 429: dropped["asked to slow down"] += 1
        except (OSError, KeyError, ValueError): pass
        if wait is None: raise ValueError("no answer")
        time.sleep(wait)

def listed(text):
    return json.loads(text[text.index("["):text.rindex("]") + 1])

# ---- Grammar: a correct sentence, and the same with the mistakes people make ------------------------

GRAMMAR = """You make training data for a {language} grammar checker. For each numbered sentence write how a person who makes GRAMMAR mistakes would type it in a chat.
Put 1 to 3 real, clearly wrong grammar mistakes in each, a different mix every time: {kinds}.
Every result must be definitely wrong {language}, not just another correct way to say it. Keep all other words exactly the same. In about a third of them also add one or two typing slips. Mostly write in lowercase without a full stop.
Only {language}: no words of other languages. If a sentence is itself wrong or odd, leave it out.
Answer with a JSON array only: [{{"n": 1, "wrong": "..."}}, ...]"""
KINDS = {
    "en": "wrong verb form after did/didn't/can/to, subject and verb that do not agree, there is/are, much/many, missing or wrong article, wrong tense, wrong preposition, double comparative, wrong word order in questions, missing auxiliary verb, plural or singular, adjective for adverb",
    "uk": "wrong case ending, wrong gender of a past verb or adjective, singular verb with a plural subject, wrong preposition or case after it, wrong form after a number, -ться/-тся, не written together with the verb, a Russian form in place of the Ukrainian one",
    "ru": "wrong case ending, wrong gender of a past verb or adjective, singular verb with a plural subject, wrong preposition or case after it, wrong form after a number, -тся/-ться, не written together with the verb, missing hyphen in кто-то/по-моему, common misspellings such as вообщем",
}

def grammar(job):
    language, lines = job
    got = listed(ask(GRAMMAR.format(language=NAMES[language], kinds=KINDS[language]), "\n".join(f"{i + 1}. {t}" for i, t in enumerate(lines))))
    for one in got:
        meant = lines[int(one["n"]) - 1]; wrong = str(one["wrong"]).strip(); n = len(edits(words(wrong), words(meant)))
        # In a chat neither side starts with a capital or ends with a full stop.
        if wrong[:1].islower() and not re.match(r"I\b|[A-ZА-ЯІЇЄҐ]{2}", meant): meant = meant[0].lower() + meant[1:]
        if not re.search(r"[.!?…]$", wrong): meant = meant.rstrip(".")
        if not 1 <= n <= 6 or n > len(words(meant)) * 0.7: dropped["grammar: too few or many changes"] += 1; continue
        if language == "en" and not right_language(wrong, "en") or norm(wrong) in secret or norm(meant) in secret: dropped["grammar: language or test"] += 1; continue
        yield {"kind": "grammar", "language": language, "typed": wrong, "meant": meant}

# ---- Rewriting: invented messages, answered under the very instructions of the app --------------------

ABOUT = """work chat|a bug in a program|asking a friend for help|cancelling plans|apologising|a delivery that is late|a complaint to a shop|a job application|a game with friends|a new feature I made|a side project launch|a trip|a birthday|renting a flat|a doctor's appointment|a school or university task|feedback for a colleague|asking for money back|a football match|a film or series|news about AI|something funny that happened|a question in a support forum|a message to a boss|a message to parents|selling something used|a recipe|a pull request|a meeting summary|a post for social media|weather and mood|learning a language|a gym plan|a pet|music|a car repair|a thank you|inviting people|disagreeing politely|explaining a decision""".split("|")
INVENT = """Invent {n} different messages that real people are about to send, all in {language}. Topics: {topics}.
Write them as people type in a hurry: casual, with typing slips, missing commas and some grammar mistakes, mostly lowercase. Each has to make sense by itself. Lengths: some one sentence, most two to four sentences, one or two with line breaks. Now and then a name, a number, a date, a link, an @mention or an emoji. Pure {language}, except for usual technical words.
Answer with a JSON array of strings only."""
OWN = """Invent {n} different instructions that people could save as their own style in a rewriting tool, such as for posts on X, commit messages, a tweet without hashtags, a polite email, bullet points, a headline, a shorter version, a pirate, a haiku, a support answer, a changelog line, a LinkedIn post, explaining to a child. Vary length: from three words to five sentences. Some in Ukrainian or Russian, most in English. They must say how to write, not what about.
Answer with a JSON array of strings only."""
EXTRA = "\n\nThis answer is an example that others will learn from, so do it very well: natural {language} as a native speaker writes it, no invented facts, and a clear difference in style where the instruction asks for one."

def rewrite(job):
    language, topics, seed, own = job; rng = random.Random(seed)
    for text in listed(ask("You write realistic messages.", INVENT.format(n=len(topics), language=NAMES[language], topics="; ".join(topics)), 1.0)):
        text = str(text).strip()
        if not 3 <= len(words(text)) <= 120 or not right_language(text, language): dropped["message: language or length"] += 1; continue
        mine = rng.choice(own) if own and rng.random() < 0.35 else None
        style = rng.choice(["improve"] * 4 + ["fix", "simple", "business", "business", "academic", "casual", "casual", "larp", "larp"]); tone = rng.choice(["keep"] * 6 + [t for t in prompts.TONES if t != "keep"])
        system, user = prompts.system(style, tone, mine), prompts.user(text, mine)
        try: answer = ask(system + EXTRA.format(language=NAMES[language]), user, 0.6)
        except ValueError: dropped["rewrite: no answer"] += 1; continue
        keep = re.findall(r"https?://\S+|@\w+", text) if not mine else []
        translated = mine and re.search("english|англ|ukrain|украин|україн|russian|рос|рус", mine.lower())
        if not answer or len(answer) > 1500 or (not mine and len(answer) > 4 * len(text) + 300): dropped["rewrite: length"] += 1; continue
        if not translated and not right_language(answer, language): dropped["rewrite: language"] += 1; continue
        if any(k.rstrip(".,!)") not in answer for k in keep): dropped["rewrite: lost a link or name"] += 1; continue
        if not mine and style != "larp" and not set(re.findall(r"\d+", answer)) <= set(re.findall(r"\d+", text)): dropped["rewrite: new number"] += 1; continue
        if re.search(r"(?i)^(here is|here's|sure[,!]|ось |вот )", answer) or "<text>" in answer: dropped["rewrite: chatter"] += 1; continue
        yield {"kind": "rewrite", "language": language, "style": "own" if mine else style, "system": system, "user": user, "meant": answer}

# ---- Chats: correct everyday messages, for the model that guesses the next words -----------------------

CHAT = """Write {n} different messages that real people send in {language}: in Discord, Telegram or WhatsApp chats, in comments, short emails and posts. Topics: {topics}.
Spell them correctly, like a native speaker who types casually: natural everyday wording, now and then slang, contractions or an emoji, sometimes no full stop at the end. Mix lengths: many of one short sentence, many of two or three sentences, a few longer ones. Vary who writes: friends, gamers, colleagues, developers, students, parents, customers.
Pure {language}, natural and idiomatic, never translated from another language. Only usual technical words and names may be in Latin letters.
Answer with a JSON array of strings only."""
TALK = """playing a game together|a raid or a match tonight|a Discord server|a stream or a video|memes|a new phone or laptop|fixing a computer|code review|a deadline|a stand-up meeting|homework|exams|a lecture|dinner plans|groceries|a doctor|a pet|weekend plans|holidays|a concert|a gift|moving house|the weather|a bus or train|a taxi|a late reply|good news|bad news|congratulations|a quarrel and making up|asking for a favour|money between friends|selling on a marketplace|ordering food|a hotel|a broken thing|a new job|a salary|a hobby|a book|a series|sport|the gym|cooking|kids|parents|neighbours|a party|a date""".split("|")

def chat(job):
    language, topics, n = job
    for text in listed(ask("You write realistic messages.", CHAT.format(n=n, language=NAMES[language], topics="; ".join(topics)), 1.0)):
        text = str(text).strip()
        if not 2 <= len(words(text)) <= 90 or not right_language(text, language): dropped["chat: language or length"] += 1; continue
        if norm(text) in secret: dropped["chat: test"] += 1; continue
        yield {"kind": "chat", "language": language, "text": text}

def main():
    have = [json.loads(l) for l in open(path, encoding="utf-8")] if path.exists() else []
    count = collections.Counter((r["kind"], r["language"]) for r in have); seed = len(have); rng = random.Random(1000 + seed)
    share = {"en": 0.34, "uk": 0.34, "ru": 0.32}; jobs = []
    if a.grammar:
        from build_data import tatoeba
        used = {norm(r["meant"]) for r in have if r["kind"] == "grammar"}
        for code, language in (("eng", "en"), ("ukr", "uk"), ("rus", "ru")):
            missing = round(a.grammar * share[language]) - count["grammar", language]
            pool = [t for t in tatoeba(code, language) if 4 <= len(words(t)) <= 18 and norm(t) not in used][-max(0, int(missing * 1.25)):] if missing > 0 else []
            jobs += [(grammar, (language, pool[i:i + 12])) for i in range(0, len(pool), 12)]
    if a.rewrites:
        styles = folder / f"{a.out}-styles.json"
        if not styles.exists():
            found = [s for _ in range(max(1, min(12, a.rewrites // 60))) for s in listed(ask("You are inventive.", OWN.format(n=15), 1.0)) if isinstance(s, str)]
            styles.write_text(json.dumps(sorted(set(found)), ensure_ascii=False, indent=1), encoding="utf-8")
        own = json.loads(styles.read_text(encoding="utf-8"))
        for language in share:
            missing = round(a.rewrites * share[language]) - count["rewrite", language]
            jobs += [(rewrite, (language, rng.sample(ABOUT, 8), rng.random(), own)) for _ in range(int(max(0, missing) * 1.15 / 8 + 0.99))]
    if a.chats:
        # Ukrainian is the weakest, so it gets more.
        for language, part in (("en", 0.3), ("uk", 0.4), ("ru", 0.3)):
            missing = round(a.chats * part) - count["chat", language]
            jobs += [(chat, (language, rng.sample(TALK, 6), 25)) for _ in range(int(max(0, missing) * 1.1 / 25 + 0.99))]
    rng.shuffle(jobs); made = collections.Counter(); start = shown = time.time()
    def run(job):
        try: return list(job[0](job[1]))
        except Broke: return []
        except (ValueError, KeyError, IndexError, TypeError) as e: dropped[f"{job[0].__name__}: {type(e).__name__}"] += 1; return []
    with open(path, "a", encoding="utf-8") as f, concurrent.futures.ThreadPoolExecutor(a.places) as pool:
        for i, done in enumerate(concurrent.futures.as_completed([pool.submit(run, j) for j in jobs])):
            for row in done.result(): f.write(json.dumps(row, ensure_ascii=False) + "\n"); made[row["kind"], row["language"]] += 1
            f.flush()
            if time.time() - shown > 60: shown = time.time(); print(f"{i + 1}/{len(jobs)} jobs, {sum(made.values())} examples, ${spent:.3f}, {(shown - start) / 60:.0f} min", flush=True)
    print(f"{a.model}: {dict(made)}\ndropped {dict(dropped)}\nanswers over the own key {billed[True]}, others {billed[False]}\n${spent:.4f} in {time.time() - start:.0f} s" + (", STOPPED at the spending limit" if spent >= a.budget else ""), flush=True)

if __name__ == "__main__": main()

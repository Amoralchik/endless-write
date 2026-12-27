"""Turns correct sentences into ones typed in a hurry. How often each kind of slip happens is counted from the typos the
app has learned on this computer, when there are any. Only the four counts are used, never the words."""
import collections, os, pathlib, random, re

ROWS = {
    "en": ["qwertyuiop", "asdfghjkl", "zxcvbnm"],
    "ru": ["йцукенгшщзхъ", "фывапролджэ", "ячсмитьбю"],
    "uk": ["йцукенгшщзхї", "фівапролджє", "ячсмитьбю"],
}

def neighbours(rows):
    near = collections.defaultdict(str)
    for y, row in enumerate(rows):
        for x, c in enumerate(row):
            for v, u in ((y, x - 1), (y, x + 1), (y - 1, x), (y - 1, x + 1), (y + 1, x - 1), (y + 1, x)):
                if 0 <= v < len(rows) and 0 <= u < len(rows[v]): near[c] += rows[v][u]
    return near

NEAR = {language: neighbours(rows) for language, rows in ROWS.items()}

# Mistakes of spelling and grammar: what is right, and how it is often written. The result has to be wrong for sure, or the
# model would learn to change good sentences.
HABITS = {
    "en": [(r"\bdoesn't\b", "don't"), (r"\bthan\b", "then"), (r"\byou're\b", "your"), (r"\bthey're\b", "their"), (r"\bit's\b", "its"), (r"\btoo\b", "to"),
           (r"n't\b", "nt"), (r"'(m|ve|ll|s)\b", r"\1"), (r"\b(I|he|she|we|they|is|was|have|has|had|need|bought|got|want) an? ", r"\1 "), (r"\b(he|she|it) has\b", r"\1 have"),
           (r"\b(we|you|they|there) were\b", r"\1 was"), (r"\b(we|you|they|there) are\b", r"\1 is"), (r"\b((?:he|she|it) [a-z]{3,}[^s\W])s\b", r"\1"),
           (r"\b((?:two|three|four|five|many|few|several|these|those) [a-z]{2,}[^s\W])s\b", r"\1"), (r"\b(want|wants|wanted|need|needs|going|have|has|had) to (?=[a-z]+)", r"\1 "),
           (r"ie", "ei"), (r"([a-z])\1", r"\1"), (r"\bmuch (?=[a-z]+er\b)", "much more "), (r"\ba lot\b", "alot")],
    "ru": [(r"ться\b", "тся"), (r"тся\b", "ться"), (r"\bне (?=[а-я]{3})", "не"), (r"\b(кто|что|как|где|когда|какой|какая|какие)-(то|нибудь)\b", r"\1 \2"), (r"\bпо-", "по"),
           (r"нн", "н"), (r"сс", "с"), (r"(?<=[бвгдклмнпрст])о(?=[бвгдклмнпрст])", "а"), (r"(?<=[бвгдклмнпрст])е(?=[бвгдклмнпрст])", "и"), (r"ь", ""), (r"\bсд", "зд"),
           (r"\bв общем\b", "вообщем"), (r"сч", "щ"), (r"ого\b", "ова"), (r"\bэт", "ет"), (r"\b((?:они|люди|дети|друзья) [а-я]{2,})ут\b", r"\1ет"), (r"\b((?:они|люди|дети|друзья) [а-я]{2,})ят\b", r"\1ит"),
           (r"\b((?:вижу|видел|видела|купил|купила|знаю|люблю|нашел|нашла|читаю|открой|хочу) [а-я]{3,})у\b", r"\1а"), (r"\b((?:мы|вы|они) [а-я]{2,})ли\b", r"\1л"), (r"\bпри([дш])", r"прий\1")],
    "uk": [(r"ться\b", "тся"), (r"\bне (?=[а-яіїєґ]{3})", "не"), (r"[’'ʼ](?=[яюєї])", ""), (r"[’'ʼ](?=[яюєї])", "ь"), (r"є", "е"), (r"ї", "і"), (r"і", "и"), (r"и", "і"), (r"ії\b", "іі"),
           (r"нн", "н"), (r"(?<=[бвгдклмнпрст])и(?=[бвгдклмнпрст])", "е"), (r"(?<=[бвгдклмнпрст])е(?=[бвгдклмнпрст])", "и"), (r"ь", ""),
           (r"\bбрати участь\b", "приймати участь"), (r"\bберу участь\b", "приймаю участь"), (r"\b((?:вони|люди|діти|друзі) [а-яіїєґ]{2,})ють\b", r"\1є"),
           (r"\b((?:бачу|бачив|бачила|купив|купила|знаю|люблю|знайшов|читаю|хочу) [а-яіїєґ]{3,})у\b", r"\1а"), (r"\b((?:ми|ви|вони) [а-яіїєґ]{2,})ли\b", r"\1в"),
           # Russian that slips in.
           (r"\bщо\b", "что"), (r"\bтебе\b", "тебя"), (r"\bмене\b", "меня"), (r"\bдуже\b", "очень"), (r"\bзараз\b", "сейчас"), (r"\bякщо\b", "если"), (r"\bтільки\b", "только"),
           (r"\bробити\b", "делать"), (r"\bсьогодні\b", "сегодня"), (r"\bбільше\b", "больше"), (r"\bпотім\b", "потом"), (r"\bколи\b", "когда"), (r"\bйого\b", "его"), (r"ого\b", "аго")],
}

VOCAB = {language: {line.split()[0].lower() for line in (pathlib.Path(__file__).resolve().parent.parent / "data" / f"{language}.txt").read_text(encoding="utf-8-sig").splitlines() if line.strip()} for language in ROWS}

KINDS = ("swap", "drop", "add", "near")

def kind(typed, meant):
    if len(typed) == len(meant):
        wrong = [i for i in range(len(typed)) if typed[i] != meant[i]]
        if len(wrong) == 1: return "near"
        if len(wrong) == 2 and wrong[1] == wrong[0] + 1 and typed[wrong[0]] == meant[wrong[1]] and typed[wrong[1]] == meant[wrong[0]]: return "swap"
    if len(typed) + 1 == len(meant) and any(meant[:i] + meant[i + 1:] == typed for i in range(len(meant))): return "drop"
    if len(typed) == len(meant) + 1 and any(typed[:i] + typed[i + 1:] == meant for i in range(len(typed))): return "add"

def habits_of_the_user():
    counts = collections.Counter({"swap": 10, "drop": 10, "add": 5, "near": 10})
    path = pathlib.Path(os.environ.get("LOCALAPPDATA", ""), "EndlessWriteBlood", "my-typos.txt")
    if path.exists():
        for line in path.read_text(encoding="utf-8-sig").splitlines():
            parts = line.split(maxsplit=2)
            if len(parts) == 3 and not line.startswith("#"):
                found = kind(parts[0].lower(), parts[2].lower())
                if found: counts[found] += min(5, int(parts[1]) if parts[1].isdigit() else 1)
    return [counts[k] for k in KINDS]

def slip(word, language, weights, rng):
    how = rng.choices(KINDS, weights)[0]
    # The first letter is seldom wrong.
    i = rng.randrange(0 if rng.random() < 0.15 else 1, len(word))
    if how == "swap" and i + 1 < len(word): return word[:i] + word[i + 1] + word[i] + word[i + 2:]
    if how == "drop": return word[:i] + word[i + 1:]
    close = NEAR[language].get(word[i].lower())
    if not close: return word
    if how == "add": return word[:i] + (word[i] if rng.random() < 0.5 else rng.choice(close)) + word[i:]
    return word[:i] + rng.choice(close) + word[i + 1:]

def spoil(text, language, weights, rng):
    """A sentence with one or more mistakes."""
    for _ in range(20):
        out = text
        for _ in range(rng.choices((0, 1, 2), (35, 45, 20))[0]):
            old, new = rng.choice(HABITS[language])
            places = list(re.finditer(old, out))
            if places:
                m = rng.choice(places); out = out[:m.start()] + m.expand(new) + out[m.end():]
        parts = re.split(r"(\W+)", out)
        spots = [i for i, p in enumerate(parts) if len(p) > 2 and p.isalpha()]
        share = rng.choice((0, 0.1, 0.2, 0.35))
        for i in spots:
            if rng.random() < share:
                new = slip(parts[i], language, weights, rng)
                # Mostly not another real word, which could be right too.
                if new.lower() not in VOCAB[language] or rng.random() < 0.15: parts[i] = new
        out = "".join(parts)
        if out.strip() and out != text: return out
    return None

if __name__ == "__main__":
    from common import test_set
    rng, weights = random.Random(1), habits_of_the_user()
    print(dict(zip(KINDS, weights)))
    for language, _, accepted in list(test_set())[::4]: print(language, "|", accepted[0], "->", spoil(accepted[0], language, weights, rng))

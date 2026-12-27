"""What the app asks, and how an answer is judged."""
import difflib, pathlib, re, unicodedata

HERE = pathlib.Path(__file__).resolve().parent
WORK = HERE / "work"

def prompt():
    """The instruction exactly as the app sends it, so that training and use never drift apart."""
    source = (HERE.parent / "blood/app/ai.blood").read_text(encoding="utf-8")
    text = re.search(r'const CORRECT: str = "((?:[^"\\]|\\.)*)"', source).group(1)
    return text.replace("\\n", "\n").replace('\\"', '"')

def messages(typed, meant=None):
    out = [{"role": "system", "content": prompt()}, {"role": "user", "content": f"<text>\n{typed}\n</text>"}]
    return out if meant is None else out + [{"role": "assistant", "content": meant}]

def test_set(path=HERE / "test.tsv"):
    for line in pathlib.Path(path).read_text(encoding="utf-8").splitlines():
        if line and not line.startswith("#"):
            language, typed, meant = line.split("\t")
            yield language, typed, [typed] if meant == "=" else meant.split("|")

def tidy(answer):
    """Like tidy in ai.blood."""
    answer = re.sub(r"^\s*<think>.*?</think>", "", answer, flags=re.S).strip()
    return re.sub(r"^<text>\s*|\s*</text>$", "", answer).strip()

def words(text):
    """Capitals and punctuation do not count: the app has rules for those."""
    text = unicodedata.normalize("NFC", text).lower().replace("’", "'").replace("ʼ", "'").replace("ё", "е")
    return re.findall(r"[^\W_]+(?:['-][^\W_]+)*", text)

def edits(old, new):
    ops = difflib.SequenceMatcher(None, old, new, autojunk=False).get_opcodes()
    return {(a, b, " ".join(new[c:d])) for op, a, b, c, d in ops if op != "equal"}

def judge(typed, answer, accepted):
    """(right changes, wrong changes, missed changes, whole answer right) against the closest accepted answer."""
    old, got = words(typed), words(answer)
    def one(meant):
        want, have = edits(old, words(meant)), edits(old, got)
        return len(want & have), len(have - want), len(want - have), got == words(meant)
    return max((one(m) for m in accepted), key=lambda r: (r[3], r[0] - r[1] - r[2]))

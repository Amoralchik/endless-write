"""The instructions of the app for rewriting, read from ai.blood itself."""
import re
from common import HERE
SOURCE = (HERE.parent / "blood/app/ai.blood").read_text(encoding="utf-8")
plain = lambda s: s.replace("\\n", "\n").replace('\\"', '"')
const = lambda name: plain(re.search(rf'const {name}: str = "((?:[^"\\]|\\.)*)"', SOURCE).group(1))
def pairs(name):
    body = SOURCE[SOURCE.index(f"pub const {name}"):]; body = body[:body.index("\n]")]
    return {a: const("LARP") if c == "LARP" else plain(c[1:-1]) for a, c in re.findall(r'\("(\w+)", "[^"]*", (LARP|"(?:[^"\\]|\\.)*")\)', body)}
STYLES, TONES = pairs("STYLES"), pairs("TONES")

def system(style, tone, own=None):
    if own: return const("TASK") + const("OWN") + own + ("\n" + TONES[tone].strip() if TONES[tone] else "")
    return const("TASK") + const("LANGUAGE") + ("" if style == "larp" else const("FAITHFUL")) + STYLES[style] + TONES[tone]

def user(text, own=None):
    out = f"<text>\n{text}\n</text>"
    if own: return out
    low = text.lower(); has = lambda letters: any(c in low for c in letters)
    language = "Ukrainian" if has("іїєґ") and not has("ыэёъў") else "Russian" if has("ыэё") and not has("іў") else ""
    where = f"in {language}, the language of the text" if language else "in the same language as the text above. Do not translate it"
    return f"{out}\nReply with the edited text only, {where}. Keep every name, @mention, link and emoji."

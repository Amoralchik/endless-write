"""Whether a text is in the language it should be in."""
import re

def right_language(text, language):
    low = text.lower(); cyrillic = len(re.findall("[а-яіїєґё]", low)); latin = len(re.findall("[a-z]", re.sub(r"https?://\S+|[@#]\w+", "", low)))
    if language == "en": return cyrillic == 0
    if cyrillic < latin: return False
    return not re.search("[ыэёъ]" if language == "uk" else "[іїєґ]", low)

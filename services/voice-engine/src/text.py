import re
import unicodedata

MAX_TEXT = 8000
URL = re.compile(r"https?://[^\s<>]+", re.IGNORECASE)
SECTIONS = re.compile(r"(?<=[.!?])\s+")
ABBREVIATIONS = {"sr.": "señor", "sra.": "señora", "dra.": "doctora", "dr.": "doctor", "av.": "avenida"}
ABBREVIATION = re.compile(r"\b(?:" + "|".join(re.escape(value) for value in ABBREVIATIONS) + ")", re.IGNORECASE)
EMOJI = {
    "👋": " saludo ", "🎮": " videojuego ", "❤": " corazón "
}


def normalize(value: str) -> str:
    value = unicodedata.normalize("NFKC", value)
    value = URL.sub(" enlace ", value)
    value = ABBREVIATION.sub(lambda match: ABBREVIATIONS[match.group().lower()], value)
    output = []
    for char in value:
        category = unicodedata.category(char)
        if char in EMOJI:
            output.append(EMOJI[char])
        elif not category.startswith("C") and char != "\ufe0f":
            output.append(char)
        elif char.isspace():
            output.append(" ")
    return " ".join("".join(output).split())


def chunks(text: str, maximum: int = 250):
    """Keep sentences together when possible and split at word boundaries."""
    pending = ""
    for section in SECTIONS.split(text):
        if len(section) <= maximum:
            if pending and len(pending) + len(section) + 1 > maximum:
                yield pending
                pending = ""
            pending = (pending + " " + section).lstrip()
            continue
        if pending:
            yield pending
            pending = ""
        for word in section.split():
            if pending and len(pending) + len(word) + 1 > maximum:
                yield pending
                pending = ""
            pending = (pending + " " + word).lstrip()
    if pending:
        yield pending

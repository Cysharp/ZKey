# Makes src/ZKey/Assets/words-en.txt, the words Latin mode completes to, from the English
# word list of the AOSP keyboard (Apache License 2.0):
#
#   https://android.googlesource.com/platform/packages/inputmethods/LatinIME/+/refs/heads/main/dictionaries/en_wordlist.combined.gz
#
#   python make-words-en.py en_wordlist.combined words-en.txt
#
# Kept: the words of letters (with apostrophes inside: don't) that are common enough,
# without the ones the list marks as offensive or as no word at all. Each line is the word,
# a tab and its frequency (0-255, a logarithmic scale). The lines are in the order of the
# words' keys, which is what the keyboard searches by: lower case, apostrophes left out.
import re
import sys

MIN_FREQUENCY = 60
MAX_LENGTH = 24
ENTRY = re.compile(r"^ word=([^,]+),f=(\d+)(,.*)?$")
ORIGINAL = re.compile(r",originalFreq=(\d+)")
WORD = re.compile(r"^[A-Za-z]+(?:'[A-Za-z]+)*$")


def key(word):
    return word.replace("'", "").lower()


def main(source, target):
    words = {}
    with open(source, encoding="utf-8") as lines:
        for line in lines:
            match = ENTRY.match(line.rstrip("\n"))
            if not match:
                continue
            word, frequency, rest = match.group(1), int(match.group(2)), match.group(3) or ""
            # Some words are set lower than they were counted (app: 40 for 90), which suits
            # a keyboard that corrects unasked. Here nothing is corrected: the count stands.
            original = ORIGINAL.search(rest)
            if original:
                frequency = max(frequency, int(original.group(1)))
            if "not_a_word=true" in rest or "possibly_offensive=true" in rest:
                continue
            if frequency < MIN_FREQUENCY or len(word) > MAX_LENGTH or not WORD.match(word):
                continue
            # A single letter is nothing to complete to, except the one that is written in upper case.
            if len(word) == 1 and word != "I":
                continue
            words[word] = max(frequency, words.get(word, 0))

    ordered = sorted(words.items(), key=lambda item: (key(item[0]), item[0]))
    with open(target, "w", encoding="utf-8", newline="\n") as out:
        for word, frequency in ordered:
            out.write(f"{word}\t{frequency}\n")
    print(f"{len(ordered)} words")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])

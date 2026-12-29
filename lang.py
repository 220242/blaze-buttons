#!/usr/bin/env python3
"""Перевод: у каждой русской строки в коде должна быть пара в en.txt.

python3 lang.py          проверить программу и все модули
python3 lang.py missing  показать, чего не хватает, в готовом для en.txt виде

en.txt лежит рядом с кодом: src/App/en.txt и src/Modules/<Имя>/en.txt. Строка файла: русский текст, табуляция, английский.
Перенос строки пишется как \\n, в тексте для Windows как \\r\\n. Пробелы по краям важны: из кусков складываются фразы.
"""
import glob
import os
import re
import sys

RUSSIAN = re.compile("[А-Яа-яЁё]")
ESCAPES = {"n": "\n", "r": "\r", "t": "\t", "0": "\0"}
# Журнал не переводится: его читают, когда разбираются с ошибкой.
LOG = re.compile(r"(?:\bLog\.Write|\bSafe\.\w+(?:<[^>]*>+)?|\b[Hh]ost\.Log|\bHost\.Error|\bhost\.Error|\bh\.Error|\blog|\bcomplain)\s*\(")
STRING = re.compile(r'"((?:[^"\\]|\\.)*)"')
CHAR = re.compile(r"'(\\.[^']*|[^\\])'")


def unescape(text):
    return re.sub(r"\\(u[0-9a-fA-F]{4}|.)", lambda m: chr(int(m.group(1)[1:], 16)) if len(m.group(1)) == 5 else ESCAPES.get(m.group(1), m.group(1)), text)


def literals(path):
    """Русские строки файла, кроме тех, что идут только в журнал."""
    code = open(path, encoding="utf-8-sig").read()
    at, end, start = 0, len(code), 0
    while at < end:
        two = code[at:at + 2]
        if two == "//":
            at = code.find("\n", at) % (end + 1)
            continue
        if two == "/*":
            at = code.find("*/", at) + 2
            continue
        text = None
        if two == '@"':
            stop = at + 2
            while code[stop] != '"' or code[stop + 1:stop + 2] == '"':
                stop += 2 if code[stop] == '"' else 1
            text, begin, at = code[at + 2:stop].replace('""', '"'), at, stop + 1
        elif code[at] == '"':
            m = STRING.match(code, at)
            text, begin, at = unescape(m.group(1)), at, m.end()
        elif code[at] == "'":
            at = CHAR.match(code, at).end()
            continue
        else:
            if code[at] in ";{}":
                start = at + 1
            at += 1
            continue
        if RUSSIAN.search(text) and not LOG.search(code, start, begin):
            yield text


def plain(text):
    return text.replace("\\r", "\r").replace("\\n", "\n")


def table(folder):
    path = os.path.join(folder, "en.txt")
    pairs = {}
    if not os.path.exists(path):
        return pairs
    for number, line in enumerate(open(path, encoding="utf-8").read().split("\n"), 1):
        if not line or line.startswith("#"):
            continue
        both = line.split("\t")
        if len(both) != 2 or not both[1] or RUSSIAN.search(both[1]):
            sys.exit("%s:%d: нужны русский текст, табуляция и английский" % (path, number))
        key = plain(both[0])
        if key in pairs:
            sys.exit("%s:%d: строка повторяется" % (path, number))
        if [key[:1] == " ", key[-1:] == " "] != [both[1][:1] == " ", both[1][-1:] == " "]:
            sys.exit("%s:%d: пробелы по краям не совпадают" % (path, number))
        pairs[key] = plain(both[1])
    return pairs


def folders():
    return ["src/App"] + sorted(os.path.dirname(p) for p in glob.glob("src/Modules/*/"))


def missing(folder):
    have, seen = table(folder), []
    for path in sorted(glob.glob(folder + "/*.cs")):
        if path.endswith("/Lang.cs"):
            continue   # названия самих языков
        for text in literals(path):
            if text not in have and text not in seen:
                seen.append(text)
    return seen


if __name__ == "__main__":
    os.chdir(os.path.dirname(os.path.abspath(__file__)))
    bad = 0
    for folder in folders():
        for text in missing(folder):
            bad += 1
            line = text.replace("\r", "\\r").replace("\n", "\\n")
            print(line if sys.argv[1:] == ["missing"] else "%s/en.txt: нет перевода «%s»" % (folder, line))
    sys.exit(1 if bad and sys.argv[1:] != ["missing"] else 0)

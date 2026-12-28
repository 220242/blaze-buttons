#!/usr/bin/env python3
"""Самостоятельные модули. Готовые файлы и список modules.json лежат в ветке modules, у каждого модуля свой номер.

publish <ветка modules> <библиотеки .NET>  собрать только те модули, у которых вырос номер, и обновить список
bundle  <ветка modules> <папка>            взять готовые модули для выпуска программы, список для неё вывести на экран
"""
import hashlib, json, os, re, shutil, subprocess, sys, tempfile

import lang

REPO = "220242/blaze-buttons"
HERE = os.path.dirname(os.path.abspath(__file__))
SOURCES = os.path.join(HERE, "src", "Modules")


def read(path):
    with open(path, encoding="utf-8-sig") as f:
        return f.read()


def sha(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


def number(v):
    return tuple(int(x) for x in v.split("."))


def describe(name):
    """Что написано в исходниках: сведения, отпечаток исходников и последняя запись истории."""
    folder = os.path.join(SOURCES, name)
    code, mark = "", hashlib.sha256()
    for f in sorted(os.listdir(folder)):
        path = os.path.join(folder, f)
        if f == "CHANGELOG.md":
            continue
        with open(path, "rb") as h:
            data = h.read()
        if f.endswith(".cs"):
            code += read(path)
            data = data.replace(b"\r\n", b"\n")
            # Сам номер в отпечаток не входит: иначе его правка выглядела бы изменением модуля.
            data = re.sub(rb'Version\("[\d.]+"\)', b"Version", data)
        mark.update(f.encode() + b"\0" + data + b"\0")

    def attribute(key):
        m = re.search(r'^\[assembly: Assembly%s\("(.*)"\)\]' % key, code, re.M)
        return m.group(1) if m else ""

    risky = re.search(RISKY, code)
    if risky and "Античит:" not in attribute("Description"):
        sys.exit("%s: в коде есть %s, а в описании нет предупреждения «Античит: …»" % (name, risky.group(0)))
    version = re.sub(r"\.0$", "", attribute("FileVersion"))
    if attribute("FileVersion") != attribute("Version") or not re.fullmatch(r"\d+\.\d+\.\d+", version):
        sys.exit(name + ": номер версии должен быть вида 1.2.3.0 и одинаковым в AssemblyVersion и AssemblyFileVersion")
    history = re.search(r"^## (\S+)\n(.*?)(?=^## |\Z)", read(os.path.join(folder, "CHANGELOG.md")), re.M | re.S)
    if not history or history.group(1) != version:
        sys.exit("%s: в CHANGELOG.md первой должна быть запись %s" % (name, version))
    # Перевод того, что таблица модулей показывает ещё до загрузки файла.
    pairs, english = lang.table(folder), {}
    for text in [attribute("Title"), attribute("Description")] + [l[2:] if l.startswith("- ") else l for l in history.group(2).strip().split("\n")]:
        if lang.RUSSIAN.search(text):
            if text not in pairs:
                sys.exit("%s/en.txt: нет перевода «%s»" % (name, text))
            english[text] = pairs[text]
            if "Античит:" in text:   # описание и предупреждение показываются отдельно
                (a, b), (c, d) = text.split("Античит:"), pairs[text].split("Anti-cheat:")
                english[a.strip().rstrip(".")], english[b.strip()] = c.strip().rstrip("."), d.strip()
    return {"en": english, "file": name + ".dll", "name": attribute("Title"), "about": attribute("Description"), "author": attribute("Company"),
            "device": attribute("Trademark"), "version": version, "source": mark.hexdigest(), "changes": history.group(2).strip()}


# Модуль, который делает такое, должен предупреждать об античитах: docs/modules.md, раздел «Античиты».
RISKY = r"SendInput|mouse_event|keybd_event|\bSend\.(?:Key|Mouse|Letter)|CopyFromScreen|BitBlt|GLOBALROOT|\\\\\.\\|OpenProcess|(?:Read|Write)ProcessMemory|SetWindowsHookEx"


def names():
    return sorted(n for n in os.listdir(SOURCES) if os.path.isdir(os.path.join(SOURCES, n)))


def published(branch):
    path = os.path.join(branch, "modules.json")
    return {m["file"]: m for m in json.loads(read(path))["modules"]} if os.path.exists(path) else {}


def publish(branch, ref):
    was, now, fresh = published(branch), [], []
    api = int(re.search(r"const int Version = (\d+)", read(os.path.join(HERE, "src", "App", "Modules.cs"))).group(1))
    for name in names():
        m = describe(name)
        old = was.get(m["file"])
        if old and old["version"] == m["version"]:
            if old["source"] != m["source"]:
                sys.exit("%s изменился, а номер прежний, %s. Поднимите номер и допишите CHANGELOG.md модуля." % (name, m["version"]))
            now.append(old)
            continue
        if old and number(old["version"]) > number(m["version"]):
            sys.exit("%s: номер %s меньше выпущенного %s" % (name, m["version"], old["version"]))
        fresh.append(name)
        m["api"] = api
        now.append(m)
    if fresh:
        with tempfile.TemporaryDirectory() as out:
            subprocess.run(["sh", os.path.join(HERE, "build.sh"), out, ref], check=True)
            for m in now:
                name = m["file"][:-4]
                if name not in fresh:
                    continue
                path = "%s/%s/%s" % (name, m["version"], m["file"])
                os.makedirs(os.path.dirname(os.path.join(branch, path)), exist_ok=True)
                shutil.copy(os.path.join(out, "modules", m["file"]), os.path.join(branch, path))
                m["sha256"] = sha(os.path.join(branch, path))
                m["url"] = "https://raw.githubusercontent.com/%s/modules/%s" % (REPO, path)
                m["page"] = "https://github.com/%s/blob/main/src/Modules/%s/CHANGELOG.md" % (REPO, name)
    with open(os.path.join(branch, "modules.json"), "w", encoding="utf-8") as f:
        json.dump({"modules": now}, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print("Новые версии: " + (", ".join("%s %s" % (m["file"][:-4], m["version"]) for m in now if m["file"][:-4] in fresh) or "нет"))


def bundle(branch, out):
    have = published(branch)
    os.makedirs(out, exist_ok=True)
    for name in names():
        m, want = have.get(name + ".dll"), describe(name)
        if not m or m["version"] != want["version"] or m["source"] != want["source"]:
            sys.exit("%s %s ещё не опубликован в ветке modules" % (name, want["version"]))
        path = os.path.join(branch, name, m["version"], m["file"])
        if sha(path) != m["sha256"]:
            sys.exit(path + ": контрольная сумма не совпала со списком")
        shutil.copy(path, os.path.join(out, m["file"]))
        print("\t".join([m["file"], m["sha256"], m["name"], m["about"], m["device"], m["version"], str(m["api"])]))


if __name__ == "__main__":
    if len(sys.argv) != 4 or sys.argv[1] not in ("publish", "bundle"):
        sys.exit(__doc__)
    (publish if sys.argv[1] == "publish" else bundle)(sys.argv[2], sys.argv[3])

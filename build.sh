#!/bin/sh
# Сборка: sh build.sh <папка для результата> <папка с эталонными библиотеками .NET Framework 4.8>
# Библиотеки: NuGet Microsoft.NETFramework.ReferenceAssemblies.net48, папка build/.NETFramework/v4.8.
# Без них mcs подставляет методы Mono, которых нет в Windows.
# MODULES=<копия ветки modules>: взять готовые модули оттуда, а не собирать заново. Так собирается выпуск.
# Сборка в три шага: программа, затем модули (им нужна программа), затем программа ещё раз, уже со списком
# модулей и их контрольных сумм. По нему она отличает свои модули от сторонних и скачивает их из выпуска по одному.
set -e
cd "$(dirname "$0")"
out=${1:?укажите папку для результата}
ref=${2:?укажите папку с библиотеками .NET Framework 4.8}
mkdir -p "$out/modules"
opts="-langversion:5 -unsafe -optimize -platform:x64 -nostdlib -noconfig -lib:$ref"
refs="-r:mscorlib.dll -r:System.dll -r:System.Core.dll -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Xml.dll -r:System.Management.dll -r:System.Web.Extensions.dll"
app() { mcs $opts -target:winexe -resource:src/App/en.txt,en.txt -resource:"$out/modules.txt",modules.txt $refs $EXTRA -out:"$out/BlazeButtons.exe" src/App/*.cs; }
if [ -n "$MODULES" ]; then
    python3 modules.py bundle "$MODULES" "$out/modules" > "$out/modules.txt"
    app
    rm "$out/modules.txt"
    echo "Готово: $out"
    exit
fi
api=$(sed -n 's/.*const int Version = \([0-9]*\).*/\1/p' src/App/Modules.cs)
: > "$out/modules.txt"
app
for dir in src/Modules/*/; do
    name=$(basename "$dir")
    res=""
    [ -f "$dir"en.txt ] && res="-resource:${dir}en.txt,en.txt"
    for bin in "$dir"*.bin; do [ -f "$bin" ] && res="$res -resource:$bin,$(basename "$bin")"; done
    mcs $opts -target:library $res $refs $EXTRA -r:"$out/BlazeButtons.exe" -out:"$out/modules/$name.dll" "$dir"*.cs
    text() { sed -n "s/^\[assembly: $1(\"\(.*\)\")\]\r*\$/\1/p" "$dir"*.cs; }
    printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$name.dll" "$(sha256sum "$out/modules/$name.dll" | cut -d' ' -f1)" "$(text AssemblyTitle)" "$(text AssemblyDescription)" "$(text AssemblyTrademark)" "$(text AssemblyFileVersion | sed 's/\.0$//')" "$api" >> "$out/modules.txt"
done
app
rm "$out/modules.txt"
echo "Готово: $out"

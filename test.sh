#!/bin/sh
# Проверки: sh test.sh <папка с эталонными библиотеками .NET Framework 4.8>
# Нужны mono и xvfb: проверки измеряют текст и собирают окна, поэтому им нужен экран.
set -e
cd "$(dirname "$0")"
ref=${1:?укажите папку с библиотеками .NET Framework 4.8}
out=${2:-/tmp/blaze-tests}
rm -rf "$out"
python3 lang.py   # у каждой надписи есть перевод
EXTRA="$PWD/tests/Visible.cs" sh build.sh "$out" "$ref"
libs=""
for dll in "$out"/modules/*.dll; do libs="$libs -r:$dll"; done
mcs -langversion:5 -unsafe -platform:x64 -nostdlib -noconfig -lib:"$ref" -r:mscorlib.dll -r:System.dll -r:System.Core.dll -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Xml.dll -r:System.Web.Extensions.dll \
    -r:"$out/BlazeButtons.exe" $libs -out:"$out/Tests.exe" tests/*Tests.cs
MONO_PATH="$out/modules" LANG=C.UTF-8 xvfb-run -a mono "$out/Tests.exe"
sed -n '/^```csharp$/,/^```$/p' docs/modules.md | sed '/^```/d' > "$out/Doc.cs"
mkdir -p "$out/examples"
for example in "$out/Doc.cs" examples/*/*.cs; do
    mcs -langversion:5 -platform:x64 -target:library -nostdlib -noconfig -lib:"$ref" -r:mscorlib.dll -r:System.dll -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:"$out/BlazeButtons.exe" -out:"$out/examples/$(basename "$example" .cs).dll" "$example"
done
echo "Примеры модулей собираются."

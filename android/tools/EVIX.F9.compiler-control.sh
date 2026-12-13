#!/usr/bin/env bash
# F9-D1: isolated direct C# compilation control, no SDK project or source edits.
set -Eeuo pipefail
export LC_ALL=C
sdk="$PREFIX/lib/dotnet/sdk/10.0.109"
runtime="$PREFIX/lib/dotnet/shared/Microsoft.NETCore.App/10.0.9"
roslyn="$sdk/Roslyn/bincore"
work=$(mktemp -d "$HOME/evix-f9-d1-XXXXXX")
cd "$work"
echo '=== EVIX-F9-D1 ==='
echo '=== COMPILER IDENTITY ==='
for entry in csc.dll Microsoft.CodeAnalysis.dll Microsoft.CodeAnalysis.CSharp.dll; do
  sha256sum "$roslyn/$entry"
done
printf 'COMPILER_VERSION='
dotnet "$roslyn/csc.dll" -version
echo '=== COMPILER DISTRIBUTION ==='
find "$roslyn" -maxdepth 1 -type f -printf '%f %s\n' | sort
echo '=== DECLARED RUNTIME ==='
cat "$roslyn/csc.runtimeconfig.json"
echo '=== DECLARED DEPENDENCIES ==='
jq -r '.targets | to_entries[] | .value | to_entries[] | .key as $k | (.value.runtime // {}) | keys[] | [$k,.] | @tsv' "$roslyn/csc.deps.json"
echo '=== MINIMAL DIRECT COMPILATION ==='
cat > Probe.cs <<'EOF'
using System;
public static class Probe
{
    public static int Main()
    {
        Console.WriteLine("EVIX-CSharp-989");
        return 0;
    }
}
EOF
dotnet "$roslyn/csc.dll" -nologo -noconfig -nostdlib -target:exe -deterministic+ -out:Probe.dll "-r:$runtime/System.Private.CoreLib.dll" "-r:$runtime/System.Runtime.dll" "-r:$runtime/System.Console.dll" Probe.cs
cat > Probe.runtimeconfig.json <<'EOF'
{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.9"}}}
EOF
actual=$(dotnet Probe.dll)
printf 'PROBE_OUTPUT=%s\n' "$actual"
[[ "$actual" == EVIX-CSharp-989 ]]
sha256sum Probe.cs Probe.dll
echo '=== LOCAL AXML DIFFERENCES ==='
repo="$HOME/EVIX"
ref=e8eda32f30ed11ea28b6191c21ec86e4d6474a9c
diff -u --label published --label laboratory <(git -C "$repo" show "$ref:android/tools/EV.APK.cs.txt") "$HOME/ev-axml-hderGv/ApkReader.cs" || [[ $? == 1 ]]
echo 'DIRECT_COMPILATION_CONTROL=PASS'
echo 'EVIX_ANDROID_COMPILER=NOT_TESTED'
echo 'SOURCE_MODIFICATIONS=0'
printf 'LAB=%s\n' "$work"

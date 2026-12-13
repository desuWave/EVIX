#!/usr/bin/env bash
# F9-D2: isolated Roslyn control and minimal reference experiment.
set -Eeuo pipefail
export LC_ALL=C
umask 077
sdk="$PREFIX/lib/dotnet/sdk/10.0.109"
runtime="$PREFIX/lib/dotnet/shared/Microsoft.NETCore.App/10.0.9"
roslyn="$sdk/Roslyn/bincore"
work=$(mktemp -d "$HOME/evix-f9-d2-XXXXXX")
cd "$work"
echo '=== EVIX-F9-D2 ==='
mkdir compiler refs output
for p in csc.dll Microsoft.CodeAnalysis.dll Microsoft.CodeAnalysis.CSharp.dll csc.runtimeconfig.json csc.deps.json; do
  cp "$roslyn/$p" "compiler/$p"
  cmp "$roslyn/$p" "compiler/$p"
done
for p in System.Private.CoreLib.dll System.Runtime.dll System.Console.dll; do
  cp "$runtime/$p" "refs/$p"
  cmp "$runtime/$p" "refs/$p"
done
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
cat > output/Probe.runtimeconfig.json <<'EOF'
{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.9"}}}
EOF
echo '=== ISOLATED COMPILER ==='
dotnet exec --runtimeconfig compiler/csc.runtimeconfig.json --depsfile compiler/csc.deps.json compiler/csc.dll -version
echo '=== DIRECT COMPILATION ==='
dotnet exec --runtimeconfig compiler/csc.runtimeconfig.json --depsfile compiler/csc.deps.json compiler/csc.dll -nologo -noconfig -nostdlib -target:exe -deterministic+ -out:output/Probe.dll -r:refs/System.Private.CoreLib.dll -r:refs/System.Runtime.dll -r:refs/System.Console.dll Probe.cs
actual=$(dotnet output/Probe.dll)
printf 'PROBE_OUTPUT=%s\n' "$actual"
[[ "$actual" == EVIX-CSharp-989 ]]
echo '=== REPEATABILITY ==='
sha256sum output/Probe.dll > first.sha256
dotnet exec --runtimeconfig compiler/csc.runtimeconfig.json --depsfile compiler/csc.deps.json compiler/csc.dll -nologo -noconfig -nostdlib -target:exe -deterministic+ -out:output/Probe.dll -r:refs/System.Private.CoreLib.dll -r:refs/System.Runtime.dll -r:refs/System.Console.dll Probe.cs
sha256sum -c first.sha256
echo '=== INVENTORY ==='
sha256sum compiler/* refs/* Probe.cs output/Probe.dll
du -sk compiler refs
echo 'ISOLATED_COMPILER_CONTROL=PASS'
echo 'FULL_TERMUX_RUNTIME_STILL_REQUIRED_BY_CONTROL=YES'
echo 'EVIX_ANDROID_COMPILER=NOT_TESTED'
echo 'SOURCE_MODIFICATIONS=0'
printf 'LAB=%s\n' "$work"

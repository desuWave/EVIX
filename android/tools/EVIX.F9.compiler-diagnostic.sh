#!/usr/bin/env bash
# F9-D3A-R1-D2: inspect compiler loading and entry point in a separate package.
set -Eeuo pipefail
export LC_ALL=C
umask 077
lab="$HOME/evix-f9-d2-VrA4X2"
runtime="$PREFIX/lib/dotnet/shared/Microsoft.NETCore.App/10.0.9"
dest="$HOME/storage/downloads"
[[ -d "$dest" && -w "$dest" ]]
cd "$lab"
sha256sum -c <<'EOF'
a157b39493d8dee7fefafd93e71c56a7d89ce47dbed7af01d3f5ccf06ee0267e  compiler/Microsoft.CodeAnalysis.CSharp.dll
8c9daebf0e8f281d4043b0663dbe0d3d34f2f7e30ac6e7d4b9b0e836775e7a8a  compiler/Microsoft.CodeAnalysis.dll
1fc98da71c0042df83065726abcb7ed9904e9017838242a9ef08ce5139c251e5  compiler/csc.dll
EOF
work=$(mktemp -d "$HOME/evix-f9-diag-XXXXXX")
id="f9-d3-diag-${work##*-}"
id=$(printf '%s' "$id" | tr '[:upper:]' '[:lower:]')
name="$id.epkg"
mkdir "$work/files"
cp compiler/* Probe.cs "$work/files/"
cp "$runtime/System.Text.Encoding.CodePages.dll" "$work/files/"
cd "$work"
echo '=== EVIX-F9-D3A-R1-D2 ==='
printf '%s  %s\n' 6a84ee3fd414e68c0b94b6d23376f8e15acecc222e10017e3c47fabe64fe9370 files/System.Text.Encoding.CodePages.dll | sha256sum -c
cat > files/Diagnostic.cs <<'EOF'
using System;
using System.IO;
using System.Reflection;

public static class Diagnostic
{
    static void Say(string s)
    {
        Console.WriteLine(s);
        Console.Out.Flush();
    }

    static void Error(Exception e)
    {
        Say("EXCEPTION=" + e.ToString());
        if (e is ReflectionTypeLoadException t)
            foreach (var x in t.LoaderExceptions)
                if (x != null) Say("LOADER=" + x.ToString());
    }

    public static int Main(string[] args)
    {
        Say("DIAGNOSTIC_START");
        string root = AppContext.BaseDirectory;
        Say("BASE=" + root);
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
        {
            Say("UNRESOLVED=" + e.Name);
            return null;
        };
        bool failed = false;
        foreach (string file in new[] {
            "System.Text.Encoding.CodePages.dll",
            "Microsoft.CodeAnalysis.dll",
            "Microsoft.CodeAnalysis.CSharp.dll",
            "csc.dll" })
        {
            try
            {
                var a = Assembly.LoadFrom(Path.Combine(root, file));
                Say("LOADED=" + a.FullName);
                foreach (var r in a.GetReferencedAssemblies())
                {
                    try { Assembly.Load(r); Say("REFERENCE_OK=" + r.Name); }
                    catch (Exception e) { failed = true; Say("REFERENCE_FAIL=" + r.FullName); Error(e); }
                }
            }
            catch (Exception e) { failed = true; Error(e); }
        }
        try
        {
            var a = Assembly.LoadFrom(Path.Combine(root, "csc.dll"));
            var entry = a.EntryPoint ?? throw new Exception("No entry point");
            Say("ENTRY=" + entry.ToString());
            Say("INVOKE_START");
            object? result = entry.Invoke(null, new object[] { new string[] { "-version" } });
            Say("INVOKE_RESULT=" + (result?.ToString() ?? "null"));
            if (result is int code && code != 0) failed = true;
        }
        catch (Exception e) { failed = true; Error(e); }
        Say("DIAGNOSTIC_COMPLETE");
        return failed ? 1 : 0;
    }
}
EOF
refs=()
for p in "$runtime"/*.dll; do refs+=("-r:$p"); done
dotnet "$lab/compiler/csc.dll" -nologo -noconfig -nostdlib -nullable:enable -target:exe -deterministic+ -out:files/Diagnostic.dll "${refs[@]}" files/Diagnostic.cs
cp files/csc.runtimeconfig.json files/Diagnostic.runtimeconfig.json
echo '=== CONTROL DIAGNOSTIC ==='
dotnet files/Diagnostic.dll
echo '=== PACKAGE ==='
mapfile -t paths < <(find files -maxdepth 1 -type f -printf '%f\n' | sort)
total=0
for p in "${paths[@]}"; do
 size=$(wc -c < "files/$p" | tr -d '[:space:]')
 sha=$(sha256sum "files/$p" | cut -d ' ' -f1)
 total=$((total+size))
 jq -cn --arg p "$p" --arg s "$sha" --argjson n "$size" '{Path:$p,Size:$n,Sha256:$s}'
done > records.jsonl
jq -cs '.' records.jsonl | tr -d '\n' > inventory.json
digest=$(sha256sum inventory.json | cut -d ' ' -f1)
jq -cn --arg id "$id" --arg digest "$digest" --argjson size "$total" --slurpfile files inventory.json '{Format:2,Id:$id,Version:"1.0.0",Size:$size,Sha256:$digest,Dependencies:null,Files:$files[0]}' > manifest.json
entries=(manifest.json)
for p in "${paths[@]}"; do entries+=("files/$p"); done
zip -q "$name" "${entries[@]}"
unzip -tq "$name"
(set -o noclobber; cat "$name" > "$dest/$name")
cmp "$name" "$dest/$name"
printf 'PACKAGE_ID=%s\nARCHIVE=%s\nARCHIVE_SHA256=%s\nINVENTORY_SHA256=%s\n' "$id" "$name" "$(sha256sum "$name" | cut -d ' ' -f1)" "$digest"
printf 'core epkg install imports/%s && epkg verify %s && epkg exec %s Diagnostic.dll\n' "$name" "$id" "$id"
echo 'EXPORT=PASS'
echo 'ANDROID_DIAGNOSTIC=PENDING'

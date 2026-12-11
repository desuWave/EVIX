#!/data/data/com.termux/files/usr/bin/bash
set -Eeuo pipefail

cd "$(dirname "$0")/.."

test "$#" -eq 2

destination="$1"
archive="$2"

root="${DOTNET_ROOT:-$PREFIX/lib/dotnet}"
runtime="$root/shared/Microsoft.NETCore.App/10.0.9"

profile="$PWD/android/tools/EVIX.Extended.portable-profile.txt"

stage="$destination/runtime-stage"

managed="$destination/assets/evruntime"
native="$destination/lib/arm64-v8a"

mkdir -p "$stage" "$managed" "$native"

section=""

while IFS= read -r line || [ -n "$line" ]
do
    case "$line" in
        '[FILES]')
            section="files"
            continue
            ;;
        '[SHA256]')
            section="hashes"
            continue
            ;;
        '')
            continue
            ;;
    esac

    if [ "$section" = "files" ]; then

        case "$line" in
            */*|.*)
                exit 1
                ;;
            libcrypto.so.3|libssl.so.3|libz.so.1)
                cp -L "$PREFIX/lib/$line" "$stage/"
                ;;
            *.dll|*.so)
                cp -L "$runtime/$line" "$stage/"
                ;;
            *)
                exit 1
                ;;
        esac

    elif [ "$section" = "hashes" ]; then
        printf '%s\n' "$line"
    fi

done < "$profile" > "$destination/runtime.sha256"

for lib in "$stage/"*.so*
do
    readelf -d "$lib" > "$destination/runtime.dynamic"

    if grep -Eq 'RUNPATH|RPATH' \
        "$destination/runtime.dynamic"
    then
        patchelf --remove-rpath "$lib"
    fi

    readelf -d "$lib" > "$destination/runtime.dynamic"

    if grep -Eq 'RUNPATH|RPATH' \
        "$destination/runtime.dynamic"
    then
        exit 1
    fi
done

(
    cd "$stage"
    sha256sum --strict -c \
        "$destination/runtime.sha256"
)

echo "PORTABLE_PROFILE_HASHES=PASS"

for file in "$stage/"*.dll
do
    cp "$file" "$managed/"
done

for file in "$stage/"*.so
do
    cp "$file" "$native/"
done

cp "$stage/libcrypto.so.3" \
    "$native/libevix_crypto.so"

cp "$stage/libssl.so.3" \
    "$native/libevix_ssl.so"

cp "$stage/libz.so.1" \
    "$native/libevix_z.so"

test "$(find "$managed" -name '*.dll' | wc -l)" -eq 39

test "$(find "$native" -name '*.so' | wc -l)" -eq 7

if [[ -n "${EVIX_QUALIFIED_NATIVE_HOST:-}" ||
      -n "${EVIX_QUALIFIED_NATIVE_PTY:-}" ||
      -n "${EVIX_QUALIFIED_NATIVE_MANIFEST:-}" ]]
then
    : "${EVIX_QUALIFIED_NATIVE_HOST:?}"
    : "${EVIX_QUALIFIED_NATIVE_PTY:?}"
    : "${EVIX_QUALIFIED_NATIVE_MANIFEST:?}"

    test -f "$EVIX_QUALIFIED_NATIVE_HOST"
    test -f "$EVIX_QUALIFIED_NATIVE_PTY"
    test -f "$EVIX_QUALIFIED_NATIVE_MANIFEST"

    sha256sum -c --quiet \
        "$EVIX_QUALIFIED_NATIVE_MANIFEST"

    install -m 755 \
        "$EVIX_QUALIFIED_NATIVE_HOST" \
        "$native/libevix_clr.so"

    install -m 755 \
        "$EVIX_QUALIFIED_NATIVE_PTY" \
        "$native/libevix_pty.so"

    cmp "$EVIX_QUALIFIED_NATIVE_HOST" \
        "$native/libevix_clr.so"

    cmp "$EVIX_QUALIFIED_NATIVE_PTY" \
        "$native/libevix_pty.so"

    echo "PREQUALIFIED_NATIVE_PACKAGING=PASS"
    echo "NATIVE_REBUILD_COUNT=0"
else
    bash android/gnu-build.sh \
        android/evix-clr.c \
        "$native/libevix_clr.so"

    bash android/gnu-build.sh \
        pty-launch.c \
        "$native/libevix_pty.so"
fi

test "$(find "$native" -name '*.so' | wc -l)" -eq 9

echo "GNU_PTY_PACKAGING=PASS"

(
    cd "$destination"

    zip -q -r "$archive" \
        assets/evruntime lib/arm64-v8a
)

echo "EVIX_RUNTIME_PACKAGING=PASS"

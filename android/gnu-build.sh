#!/data/data/com.termux/files/usr/bin/bash
set -Eeuo pipefail

if [ "$#" -ne 2 ]; then
    echo "Usage: gnu-build.sh SOURCE OUTPUT" >&2
    exit 2
fi

export LC_ALL=C

source_file="$1"
output_file="$2"

cc="${EVIX_GCC:-gcc-15}"

command -v "$cc" >/dev/null
command -v patchelf >/dev/null
command -v readelf >/dev/null

macros=$(printf '\n' |
    "$cc" -dM -E -x c -)

if grep -q '^#define __clang__ ' <<< "$macros"
then
    echo "CLANG_REJECTED" >&2
    exit 1
fi

grep -q '^#define __GNUC__ ' <<< "$macros"
grep -q '^#define __ANDROID__ ' <<< "$macros"
grep -q '^#define __aarch64__ ' <<< "$macros"

tmp=$(mktemp -d)

trap 'rm -rf -- "$tmp"' EXIT

options=(
    -Os
    -flto
    -ffunction-sections
    -fdata-sections
    -Wall
    -Wextra
    -Werror
    -s
    -fPIE
    -pie
    -Wl,--gc-sections
    -Wl,-z,relro
    -Wl,-z,now
    -Wl,-z,noexecstack
    -Wl,-z,max-page-size=16384
    -Wl,-z,common-page-size=16384
)

if [ "$(basename "$source_file")" = "evix-clr.c" ]
then
    options+=(-std=c17 -D_GNU_SOURCE)
fi

"$cc" \
    "${options[@]}" \
    "$source_file" \
    -ldl \
    -o "$tmp/output"

verify_elf() {
    local binary="$1"

    readelf -h "$binary" > "$tmp/header.txt"

    grep -Eq \
        'Type:[[:space:]]+DYN' \
        "$tmp/header.txt"

    grep -Eq \
        'Machine:[[:space:]]+AArch64' \
        "$tmp/header.txt"

    readelf -lW "$binary" > "$tmp/segments.txt"

    grep -Fq \
        '/system/bin/linker64' \
        "$tmp/segments.txt"

    grep -Eq \
        '^[[:space:]]*GNU_STACK.* RW[[:space:]]' \
        "$tmp/segments.txt"

    grep -q 'GNU_RELRO' "$tmp/segments.txt"

    local segments=0
    local align
    local offset
    local address
    local -a fields

    while IFS= read -r line
    do
        read -r -a fields <<< "$line"

        if [ "${fields[0]:-}" = "LOAD" ]
        then
            align="${fields[${#fields[@]}-1]}"

            offset="${fields[1]}"
            address="${fields[2]}"

            if (( align < 16384 )); then
                echo "INVALID_ELF_ALIGNMENT=$align"
                return 1
            fi

            if (( (address - offset) % 16384 != 0 ))
            then
                echo "INVALID_ELF_CONGRUENCE"
                return 1
            fi

            segments=$((segments + 1))
        fi

    done < "$tmp/segments.txt"

    test "$segments" -gt 0
}

verify_elf "$tmp/output"

echo "ELF_BEFORE_PATCH=ET_DYN"

before=$(stat -c %s "$tmp/output")

readelf -d "$tmp/output" > "$tmp/dynamic.txt"

if grep -Eq 'RUNPATH|RPATH' "$tmp/dynamic.txt"
then
    patchelf --remove-rpath "$tmp/output"
fi

verify_elf "$tmp/output"

echo "ELF_AFTER_PATCH=ET_DYN"

readelf -d "$tmp/output" > "$tmp/dynamic.txt"

if grep -Eq 'RUNPATH|RPATH' "$tmp/dynamic.txt"
then
    echo "UNEXPECTED_RUNTIME_PATH"
    exit 1
fi

grep -Eq 'BIND_NOW|FLAGS.*NOW' "$tmp/dynamic.txt"

install -m 755 "$tmp/output" "$output_file"

printf 'GNU_BUILD=PASS SOURCE=%s\n' \
    "$(basename "$source_file")"

printf 'ELF_BEFORE_BYTES=%s\n' "$before"

printf 'ELF_AFTER_BYTES=%s\n' \
    "$(stat -c %s "$output_file")"

echo "ELF_TYPE=ET_DYN"
echo "ELF_PIE=PASS"
echo "ELF_RUNTIME_PATH=NONE"
echo "ELF_16K_ALIGNMENT=PASS"
echo "ELF_RELRO=PASS"
echo "ELF_NOEXECSTACK=PASS"
echo "GCC_SPECS_MODIFIED=NO"

set -eu
set -o pipefail

DLL="$1"

cd "$(dirname "$0")"

trap 'rm -f binary.input binary.output pipe.ready' EXIT

echo "=== BINARY STREAM REGRESSION ==="

dd if=/dev/urandom \
    of=binary.input \
    bs=1048576 count=16 \
    status=none

timeout 60s dotnet "$DLL" cat binary.input \
    > binary.output

cmp binary.input binary.output

echo "PASS: direct binary copy"

timeout 60s dotnet "$DLL" -c \
    'cat < binary.input > binary.output'

cmp binary.input binary.output

echo "PASS: binary redirection"

timeout 60s dotnet "$DLL" -c \
    'cat binary.input | cat | cat > binary.output'

cmp binary.input binary.output

echo "PASS: concurrent builtin pipeline"

timeout 60s dotnet "$DLL" -c \
    'cat binary.input | run /system/bin/cat | cat > binary.output'

cmp binary.input binary.output

echo "PASS: concurrent native pipeline"

timeout 60s dotnet "$DLL" -c \
    'run /system/bin/cat < binary.input > binary.output'

cmp binary.input binary.output

echo "PASS: native redirection"

timeout 60s dotnet "$DLL" -c \
    'cat binary.input > binary.output; cat binary.input >> binary.output'

cat binary.input binary.input |
    cmp - binary.output

echo "PASS: binary append"

echo "=== VERIFY ACTUAL CONCURRENCY ==="

rm -f pipe.ready

RESULT=$(timeout 30s dotnet "$DLL" -c \
    "run /system/bin/sh -c 'printf A; while test ! -f pipe.ready; do sleep 0.1; done; printf B' | run /system/bin/sh -c 'dd bs=1 count=1 of=/dev/null 2>/dev/null; touch pipe.ready; cat'")

test "$RESULT" = "B"
test -f pipe.ready

echo "PASS: consumer and producer overlap"

echo "=== EARLY CONSUMER TERMINATION ==="

RESULT=$(timeout 30s dotnet "$DLL" -c \
    "run /system/bin/sh -c 'while true; do printf X; done' | run /system/bin/head -c 1")

test "$RESULT" = "X"

echo "PASS: early consumer termination"

echo "=== PIPELINE EXIT STATUS ==="

if timeout 30s dotnet "$DLL" -c \
    "echo TEST | run /system/bin/sh -c 'exit 42'"
then
    echo "FAIL: exit status"
    exit 1
else
    test "$?" -eq 42
fi

echo "PASS: final stage status 42"

echo "=== LARGE BOUNDED PIPELINE ==="

dd if=/dev/zero \
    of=binary.input \
    bs=1048576 count=64 \
    status=none

timeout 90s dotnet "$DLL" -c \
    'cat binary.input | cat | run /system/bin/cat | cat > binary.output'

cmp binary.input binary.output

test "$(stat -c %s binary.output)" -eq 67108864

sha256sum binary.input binary.output

echo "PASS: 64 MiB concurrent binary pipeline"

echo "=== PIPELINE REGRESSION: PASS ==="

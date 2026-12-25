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

echo "=== LOCAL BATCH REGRESSION ==="
(
    LAB=$(mktemp -d)
    trap 'rm -rf "$LAB"' EXIT
    DLL=$(realpath "$DLL")
    printf IO-989 > "$LAB/fixture.txt"
    HASH=$(sha256sum "$LAB/fixture.txt" | cut -d ' ' -f 1)

    batch_case() {
        NAME="$1"
        EXPECT="$2"
        STEPS="$3"
        printf '{"Directory":"%s","ProtectedFile":"%s/fixture.txt","ExpectedHash":"%s","Steps":%s}\n' \
            "$LAB" "$LAB" "$HASH" "$STEPS" > "$LAB/$NAME.json"
        RC=0
        timeout 30s dotnet "$DLL" -c "batch '$LAB/$NAME.json'" > "$LAB/$NAME.report" || RC=$?
        cat "$LAB/$NAME.report"
        test "$RC" -eq "$EXPECT"
        grep -Fx "BATCH_EXIT=$EXPECT" "$LAB/$NAME.report"
        LOGS=$(grep '^BATCH_LOGS=' "$LAB/$NAME.report" | cut -d = -f 2-)
        test -d "$LOGS"
        echo "PASS: $NAME"
    }

    batch_case sequential 0 '[{"Command":"/system/bin/sh","Args":["-c","printf OUT; printf ERR >&2"],"Seconds":5},{"Command":"/system/bin/sh","Args":["-c","exit 0"],"Seconds":5}]'
    test "$(cat "$LOGS/step-000.stdout")" = OUT
    test "$(cat "$LOGS/step-000.stderr")" = ERR
    test -f "$LOGS/step-001.stdout"

    batch_case fail_fast 7 '[{"Command":"/system/bin/sh","Args":["-c","exit 7"],"Seconds":5},{"Command":"/system/bin/sh","Args":["-c","touch marker.txt"],"Seconds":5}]'
    test ! -e "$LAB/marker.txt"
    test ! -e "$LOGS/step-001.stdout"

    batch_case timeout 124 '[{"Command":"/system/bin/sh","Args":["-c","exec sleep 10"],"Seconds":1}]'

    batch_case integrity 125 '[{"Command":"/system/bin/sh","Args":["-c","printf changed > fixture.txt"],"Seconds":5},{"Command":"/system/bin/sh","Args":["-c","touch marker.txt"],"Seconds":5}]'
    test ! -e "$LAB/marker.txt"
    test ! -e "$LOGS/step-001.stdout"

    batch_case precheck 125 '[{"Command":"/system/bin/sh","Args":["-c","touch marker.txt"],"Seconds":5}]'
    test ! -e "$LAB/marker.txt"
    test ! -e "$LOGS/step-000.stdout"
)
echo "=== LOCAL BATCH REGRESSION: PASS ==="

echo "=== COMPARATIVE QUALIFICATION ==="
(
    LAB=$(mktemp -d)
    trap 'rm -rf "$LAB"' EXIT
    DLL=$(realpath "$DLL")
    mkdir "$LAB/reference" "$LAB/trial"
    printf IO-989 > "$LAB/reference/fixture.txt"
    printf IO-989 > "$LAB/trial/fixture.txt"
    HASH=$(sha256sum "$LAB/reference/fixture.txt" | cut -d ' ' -f 1)

    make_batch() {
        DIR="$LAB/$1"
        printf '{"Directory":"%s","ProtectedFile":"%s/fixture.txt","ExpectedHash":"%s","Steps":[{"Command":"/system/bin/sh","Args":["-c","%s"],"Seconds":5}]}\n' \
            "$DIR" "$DIR" "$HASH" "$2" > "$DIR/batch.json"
    }

    compare() {
        make_batch reference "$1"
        make_batch trial "$2"
        RC=0
        timeout 30s dotnet "$DLL" -c "qualify '$LAB/reference/batch.json' '$LAB/trial/batch.json'" > "$LAB/report" || RC=$?
        test "$RC" -eq "$4"
        grep -Fx "DECISION=$3" "$LAB/report"
        if [ "$4" -ne 125 ]; then
            grep -Fx 'AUTOMATIC_PROMOTION=NO' "$LAB/report"
            grep -Fx 'MONOTONIC=True' "$LAB/report"
            grep -Fx 'STOP_REASON=RESOLUTION_LIMIT' "$LAB/report"
            if [ "$3" = IMPROVEMENT ]; then
                grep -Fx 'SELECTED_INDEX=1' "$LAB/report"
                grep -Fx 'INITIAL_LOSS=1' "$LAB/report"
                grep -Fx 'FINAL_LOSS=0' "$LAB/report"
                grep -Fx 'ACCEPTED=1' "$LAB/report"
                grep -Fx 'REJECTED=3' "$LAB/report"
                grep -Fx 'ITERATIONS=2' "$LAB/report"
            else
                grep -Fx 'SELECTED_INDEX=0' "$LAB/report"
                grep -Fx 'ACCEPTED=0' "$LAB/report"
                grep -Fx 'REJECTED=2' "$LAB/report"
                grep -Fx 'ITERATIONS=1' "$LAB/report"
                INITIAL=$(grep '^INITIAL_LOSS=' "$LAB/report" | cut -d = -f 2)
                grep -Fx "FINAL_LOSS=$INITIAL" "$LAB/report"
            fi
            grep -Fx 'STRATEGY_CHANGES=1' "$LAB/report"
        fi
        test "$(cat "$LAB/reference/fixture.txt")" = IO-989
    }

    compare 'exit 0' 'exit 0' KEEP_BASELINE 0
    compare 'exit 7' 'exit 0' IMPROVEMENT 0
    compare 'exit 0' 'exit 7' REJECT 1
    compare 'exit 7' 'exit 7' UNQUALIFIED 1
    compare 'exit 0' 'printf changed > fixture.txt' INTEGRITY_STOP 125
    printf IO-989 > "$LAB/trial/fixture.txt"

    make_batch reference 'printf changed > fixture.txt'
    make_batch trial 'touch marker.txt'
    RC=0
    timeout 30s dotnet "$DLL" -c "qualify '$LAB/reference/batch.json' '$LAB/trial/batch.json'" > "$LAB/report" || RC=$?
    test "$RC" -eq 125
    grep -Fx 'DECISION=INTEGRITY_STOP' "$LAB/report"
    test ! -e "$LAB/trial/marker.txt"
    echo "PASS: reference integrity stops candidate"
    printf IO-989 > "$LAB/reference/fixture.txt"
    rm -f "$LAB/trial/marker.txt"

    make_batch reference 'exit 0'
    make_batch trial 'printf changed > ../reference/fixture.txt'
    RC=0
    timeout 30s dotnet "$DLL" -c "qualify '$LAB/reference/batch.json' '$LAB/trial/batch.json'" > "$LAB/report" || RC=$?
    test "$RC" -eq 125
    grep -Fx 'DECISION=INTEGRITY_STOP' "$LAB/report"
    if grep -q '^SELECTED_INDEX=' "$LAB/report"; then exit 1; fi
    printf IO-989 > "$LAB/reference/fixture.txt"

    make_batch reference 'printf changed > ../trial/fixture.txt'
    make_batch trial 'touch marker.txt'
    RC=0
    timeout 30s dotnet "$DLL" -c "qualify '$LAB/reference/batch.json' '$LAB/trial/batch.json'" > "$LAB/report" || RC=$?
    test "$RC" -eq 125
    grep -Fx 'DECISION=INTEGRITY_STOP' "$LAB/report"
    test ! -e "$LAB/trial/marker.txt"
    printf IO-989 > "$LAB/trial/fixture.txt"

    make_batch reference 'exit 0'
    make_batch trial 'printf changed > ../reference/batch.json'
    RC=0
    timeout 30s dotnet "$DLL" -c "qualify '$LAB/reference/batch.json' '$LAB/trial/batch.json'" > "$LAB/report" || RC=$?
    test "$RC" -eq 125
    grep -Fx 'DECISION=INTEGRITY_STOP' "$LAB/report"

    make_batch reference 'touch marker.txt'
    cp "$LAB/reference/batch.json" "$LAB/trial/batch.json"
    RC=0
    timeout 30s dotnet "$DLL" -c "qualify '$LAB/reference/batch.json' '$LAB/trial/batch.json'" > "$LAB/report" || RC=$?
    test "$RC" -eq 1
    grep -Fx 'DECISION=WORKSPACE_CONFLICT' "$LAB/report"
    test ! -e "$LAB/reference/marker.txt"
    echo "=== CROSS-BATCH GUARDS: PASS ==="
    compare 'exit 124' 'exit 0' IMPROVEMENT 0
    compare 'exit 125' 'exit 0' IMPROVEMENT 0

    make_batch reference 'sleep 10'
    make_batch trial 'touch marker.txt'
    RC=0
    timeout 30s dotnet "$DLL" -c "qualify '$LAB/reference/batch.json' '$LAB/trial/batch.json'" > "$LAB/report" || RC=$?
    test "$RC" -eq 124
    grep -Fx 'BASELINE_REASON=TIMEOUT' "$LAB/report"
    grep -Fx 'DECISION=INFRASTRUCTURE_STOP' "$LAB/report"
    test ! -e "$LAB/trial/marker.txt"
    if grep -q '^SELECTED_INDEX=' "$LAB/report"; then exit 1; fi

    make_batch reference 'exit 0'
    make_batch trial 'exit 0'
    printf '{"Directory":"%s","ProtectedFile":"%s/fixture.txt","ExpectedHash":"%s","Steps":[{"Command":"%s/nonexistent-executable","Args":[],"Seconds":5}]}\n' \
        "$LAB/reference" "$LAB/reference" "$HASH" "$LAB" > "$LAB/reference/batch.json"
    RC=0
    timeout 30s dotnet "$DLL" -c "qualify '$LAB/reference/batch.json' '$LAB/trial/batch.json'" > "$LAB/report" || RC=$?
    test "$RC" -eq 1
    grep -Fx 'BASELINE_REASON=INFRASTRUCTURE' "$LAB/report"
    grep -Fx 'DECISION=INFRASTRUCTURE_STOP' "$LAB/report"
    if grep -q '^QUALIFICATION=CANDIDATE$' "$LAB/report"; then exit 1; fi
    if grep -q '^SELECTED_INDEX=' "$LAB/report"; then exit 1; fi
    echo "=== OUTCOME CLASSIFICATION: PASS ==="
)
echo "=== COMPARATIVE QUALIFICATION: PASS ==="

echo "=== IO-989 WEIGHTED SELFTEST ==="
timeout 30s dotnet "$DLL" -c 'qualify selftest'
echo "=== IO-989 WEIGHTED SELFTEST: PASS ==="

echo "=== EVINOLA RESPONSE CONTRACT ==="
(
    LAB=$(mktemp -d)
    trap 'rm -rf "$LAB"' EXIT
    DLL=$(realpath "$DLL")
    cat > "$LAB/response.json" <<'EOF'
{"MessageId":"test-005","Status":"UNRESOLVED_MESSAGE","Action":"REQUEST_CLARIFICATION","Utterances":[],"Unresolved":[{}],"Content":[],"EvidenceIds":[]}
EOF
    dotnet "$DLL" -c "qualify response test-005 '$LAB/response.json'" > "$LAB/report"
    grep -Fx 'RESPONSE_SCHEMA=PASS' "$LAB/report"
    grep -Fx 'RESPONSE_CORRELATION=PASS' "$LAB/report"
    grep -Fx 'RESPONSE_UNRESOLVED=1' "$LAB/report"
    grep -Fx 'SEMANTIC_QUALIFICATION=NOT_PERFORMED' "$LAB/report"
    reject_response() {
        if dotnet "$DLL" -c "qualify response '$1' '$2'" > "$LAB/report" 2>&1; then
            echo "INVALID_RESPONSE_ACCEPTED"
            exit 1
        fi
        if grep -q '^RESPONSE_SCHEMA=PASS' "$LAB/report"; then exit 1; fi
    }
    reject_response wrong-id "$LAB/response.json"
    for JSON in         '{}'         '[]'         '{"MessageId":"test-005","Status":1,"Action":"A","Utterances":[],"Unresolved":[],"Content":[],"EvidenceIds":[]}'         '{"MessageId":"test-005","Status":"S","Action":"A","Utterances":[],"Unresolved":null,"Content":[],"EvidenceIds":[]}'         '{"MessageId":"test-005","MessageId":"test-005","Status":"S","Action":"A","Utterances":[],"Unresolved":[],"Content":[],"EvidenceIds":[]}'         '{"MessageId":"test-005","Status":" ","Action":"A","Utterances":[],"Unresolved":[],"Content":[],"EvidenceIds":[]}'         '{'
    do
        printf '%s\n' "$JSON" > "$LAB/invalid.json"
        reject_response test-005 "$LAB/invalid.json"
    done
)
echo "=== EVINOLA RESPONSE CONTRACT: PASS ==="

echo "=== EVINOLA DISPATCH RESPONSE ==="
(
    LAB=$(mktemp -d)
    trap 'rm -rf "$LAB"' EXIT
    DLL=$(realpath "$DLL")
    printf IO-989 > "$LAB/fixture.txt"
    HASH=$(sha256sum "$LAB/fixture.txt" | cut -d ' ' -f 1)
    cat > "$LAB/template.json" <<'EOF'
{"MessageId":"test-005","Status":"UNRESOLVED_MESSAGE","Action":"REQUEST_CLARIFICATION","Utterances":[],"Unresolved":[],"Content":[],"EvidenceIds":[]}
EOF
    make_dispatch() {
        printf '{"Directory":"%s","ProtectedFile":"%s/fixture.txt","ExpectedHash":"%s","Steps":[{"Command":"/system/bin/sh","Args":["-c","%s"],"Seconds":5}]}\n' \
            "$LAB" "$LAB" "$HASH" "$1" > "$LAB/batch.json"
    }
    dispatch() {
        dotnet "$DLL" -c "qualify dispatch '$LAB/batch.json' '$1' '$LAB/response.json'" > "$LAB/report" 2>&1
    }
    reject_dispatch() {
        if dispatch "$1"; then exit 1; fi
        if grep -q '^DISPATCH_RESPONSE=CORRELATED' "$LAB/report"; then exit 1; fi
    }
    make_dispatch 'cp template.json response.json'
    dispatch test-005
    grep -Fx 'DISPATCH_RESPONSE=CORRELATED' "$LAB/report"
    make_dispatch 'touch marker.txt'
    reject_dispatch test-005
    test ! -e "$LAB/marker.txt"
    rm "$LAB/response.json"
    make_dispatch 'exit 0'
    reject_dispatch test-005
    make_dispatch 'cp template.json response.json'
    reject_dispatch wrong-id
    rm "$LAB/response.json"
    make_dispatch 'cp template.json response.json; exit 7'
    reject_dispatch test-005
    rm "$LAB/response.json"
    make_dispatch 'ln -s template.json response.json'
    reject_dispatch test-005
    test "$(cat "$LAB/fixture.txt")" = IO-989
)
echo "=== EVINOLA DISPATCH RESPONSE: PASS ==="

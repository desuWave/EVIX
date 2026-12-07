#!/data/data/com.termux/files/usr/bin/bash
set -Eeuo pipefail

cd "$(dirname "$0")/.."

umask 077

ANDROID_JAR="$PWD/bin/android/sdk/android-36.jar"
DLL="$PWD/bin/Release/net10.0/EVIX.dll"
NATIVE="$PWD/bin/Release/net10.0/evix-pty"

test -s "$ANDROID_JAR"
test -s "$DLL"
test -s "$NATIVE"

work=$(mktemp -d "$PWD/test/apk-XXXXXX")
trap 'rm -rf -- "$work"' EXIT

mkdir -p "$work/classes" "$work/dex" "$work/assets"

echo "=== COMPILE JAVA HOST ==="

javac -encoding UTF-8 \
    --release 8 \
    -classpath "$ANDROID_JAR" \
    -d "$work/classes" \
    android/MainActivity.java \
    android/VisionService.java \
    android/CameraService.java

echo "JAVA_HOST_COMPILE=PASS"

echo "=== GENERATE DEX ==="

mapfile -d '' classes < <(
    find "$work/classes" \
        -type f -name '*.class' -print0
)

d8 --min-api 26 \
    --lib "$ANDROID_JAR" \
    --output "$work/dex" \
    "${classes[@]}"

test -s "$work/dex/classes.dex"

echo "DEX_COMPILATION=PASS"

echo "=== EMBED ORIGINAL CORE ==="

cp "$DLL" "$work/assets/EVIX.dll"
cp "$NATIVE" "$work/assets/evix-pty"

cmp "$DLL" "$work/assets/EVIX.dll"
cmp "$NATIVE" "$work/assets/evix-pty"

echo "=== COMPILE ANDROID MANIFEST WITH EV.AXML ==="

EV_AXML_DLL="${EV_AXML_DLL:-$HOME/ev-axml-hderGv/bin/Release/net8.0/EV.Axml.dll}"

test -s "$EV_AXML_DLL"

javap -constants \
    -classpath "$ANDROID_JAR" \
    'android.R$attr' \
    > "$work/android-attributes.txt"

javap -constants \
    -classpath "$ANDROID_JAR" \
    'android.R$style' \
    > "$work/android-styles.txt"

dotnet "$EV_AXML_DLL" \
    android/AndroidManifest.xml \
    "$work/android-attributes.txt" \
    "$work/android-styles.txt" \
    "$work/AndroidManifest.xml"

test -s "$work/AndroidManifest.xml"

echo "EV_AXML_MANIFEST_COMPILATION=PASS"

(
    cd "$work"

    zip -q "$work/base.apk" \
        AndroidManifest.xml \
        assets/EVIX.dll \
        assets/evix-pty
)

echo "AAPT2_FREE_PACKAGING=PASS"

(
    cd "$work/dex"
    zip -q "$work/base.apk" classes.dex
)

echo "=== ALIGN APK ==="

zipalign -f 4 "$work/base.apk" "$work/aligned.apk"

echo "=== DEVELOPMENT SIGNING KEY ==="

key="$PWD/.git/evix-development.p12"

if [ ! -f "$key" ]; then
    keytool -genkeypair \
        -storetype PKCS12 \
        -keystore "$key" \
        -storepass android \
        -keypass android \
        -alias evix \
        -keyalg RSA \
        -keysize 2048 \
        -validity 10000 \
        -dname "CN=EVIX Development"
fi

chmod 600 "$key"

echo "=== SIGN APK ==="

mkdir -p bin/android

apk="$PWD/bin/android/EVIX.Android-0.2.28-host.7.apk"

apksigner sign \
    --ks "$key" \
    --ks-key-alias evix \
    --ks-pass pass:android \
    --key-pass pass:android \
    --out "$apk" \
    "$work/aligned.apk"

echo "=== VERIFY APK ==="

apksigner verify --verbose --print-certs "$apk"
zipalign -c 4 "$apk"

echo "APK_SIGNATURE=PASS"
echo "APK_ALIGNMENT=PASS"

unzip -l "$apk"

unzip -p "$apk" assets/EVIX.dll > "$work/core.dll"
unzip -p "$apk" assets/evix-pty > "$work/native"

cmp "$DLL" "$work/core.dll"
cmp "$NATIVE" "$work/native"

echo "APK_CORE_IDENTITY=PASS"

echo "=== VERIFY BINARY MANIFEST ==="

unzip -p "$apk" AndroidManifest.xml \
    > "$work/extracted.axml"

cmp "$work/AndroidManifest.xml" \
    "$work/extracted.axml"

unzip -p "$apk" classes.dex \
    > "$work/extracted.dex"

cmp "$work/dex/classes.dex" \
    "$work/extracted.dex"

aapt dump xmltree "$apk" AndroidManifest.xml \
    > "$work/manifest-tree.log"

cat "$work/manifest-tree.log"

grep -Eq \
    'configChanges.*0x0*4a0([[:space:]]|$)' \
    "$work/manifest-tree.log"

grep -Eq \
    'windowSoftInputMode.*0x0*10([[:space:]]|$)' \
    "$work/manifest-tree.log"

grep -Eq \
    'targetSdkVersion.*0x0*24([[:space:]]|$)' \
    "$work/manifest-tree.log"

echo "APK_MANIFEST_IDENTITY=PASS"
echo "APK_DEX_IDENTITY=PASS"

aapt dump badging "$apk" || true

printf 'APK_BYTES=%s\n' "$(stat -c %s "$apk")"

sha256sum "$apk"

echo "APK_BUILD=PASS"

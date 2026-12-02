set -e
# Пароль ключа подписи НЕ хранится в репозитории. Перед сборкой задайте его:
#   export NEBULA_KS_PASS=ваш_пароль
: "${NEBULA_KS_PASS:?Задайте пароль ключа: export NEBULA_KS_PASS=... (см. README)}"
SDK=/home/user/android-sdk; BT=$SDK/build-tools/35.0.0; AJ=$SDK/platforms/android-34/android.jar
rm -rf out; mkdir -p out/res out/gen out/classes
$BT/aapt2 compile --dir res -o out/res.zip
$BT/aapt2 link -o out/base.apk -I $AJ --manifest AndroidManifest.xml --java out/gen out/res.zip --min-sdk-version 24 --target-sdk-version 34
javac -nowarn --release 8 -cp $AJ -d out/classes $(find src out/gen -name '*.java') 2>&1 | grep -v "warning" || true
$BT/d8 --min-api 24 --lib $AJ --output out $(find out/classes -name '*.class')
cp out/base.apk out/u.apk; (cd out && zip -q u.apk classes.dex)
$BT/zipalign -f 4 out/u.apk out/a.apk
[ -f key.jks ] || keytool -genkeypair -keystore key.jks -alias nebula -keyalg RSA -keysize 2048 -validity 10000 -storepass "$NEBULA_KS_PASS" -keypass "$NEBULA_KS_PASS" -dname "CN=Nebula Island" >/dev/null 2>&1
$BT/apksigner sign --ks key.jks --ks-pass "pass:$NEBULA_KS_PASS" --key-pass "pass:$NEBULA_KS_PASS" --out Nebula.apk out/a.apk
$BT/apksigner verify Nebula.apk && ls -la Nebula.apk

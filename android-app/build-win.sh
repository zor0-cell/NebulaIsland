#!/usr/bin/env bash
# Сборка APK под Windows (git-bash). Адаптация build.sh: SDK из %LocalAppData%, Java из Android Studio JBR,
# платформа android-36 вместо отсутствующей android-34. Запуск:  bash build-win.sh   (из папки android-app)
set -e
# Пароль ключа подписи НЕ хранится в репозитории. Перед сборкой задайте его:
#   export NEBULA_KS_PASS=ваш_пароль
: "${NEBULA_KS_PASS:?Задайте пароль ключа: export NEBULA_KS_PASS=... (см. README)}"
APP="$(cd "$(dirname "$0")" && pwd)"
SDK="/c/Users/user/AppData/Local/Android/Sdk"
BT="$SDK/build-tools/35.0.0"
AJ="$SDK/platforms/android-36/android.jar"
JB="/c/Program Files/Android/Android Studio/jbr/bin"
export JAVA_HOME="C:\\Program Files\\Android\\Android Studio\\jbr"
export PATH="$JB:$PATH"
cd "$APP"
rm -rf out; mkdir -p out/res out/gen out/classes
echo "[1/6] aapt2 compile"; "$BT/aapt2.exe" compile --dir res -o out/res.zip
echo "[2/6] aapt2 link";    "$BT/aapt2.exe" link -o out/base.apk -I "$AJ" --manifest AndroidManifest.xml --java out/gen out/res.zip --min-sdk-version 24 --target-sdk-version 34
echo "[3/6] javac";         "$JB/javac.exe" -nowarn --release 8 -cp "$AJ" -d out/classes $(find src out/gen -name '*.java')
echo "[4/6] d8";            "$BT/d8.bat" --min-api 24 --lib "$AJ" --output out $(find out/classes -name '*.class')
echo "[5/6] package+align"; cp out/base.apk out/u.apk; ( cd out && "$JB/jar.exe" uf u.apk classes.dex ); "$BT/zipalign.exe" -f 4 out/u.apk out/a.apk
echo "[6/6] sign";          "$BT/apksigner.bat" sign --ks key.jks --ks-pass "pass:$NEBULA_KS_PASS" --key-pass "pass:$NEBULA_KS_PASS" --out Nebula.apk out/a.apk
"$BT/apksigner.bat" verify Nebula.apk && ls -la Nebula.apk && echo "APK_OK -> скопируй Nebula.apk в windows-island/NebulaPhone.apk и пересобери exe"

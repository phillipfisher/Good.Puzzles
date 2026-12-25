#!/usr/bin/env bash
# Builds, signs, checks and uploads to TestFlight. Never submits for review and never releases.
source .github/scripts/good-games/common.sh
for name in APPLE_CERTIFICATE_BASE64 APPLE_CERTIFICATE_PASSWORD APPLE_PROVISIONING_PROFILE_BASE64 \
  APP_STORE_CONNECT_ISSUER_ID APP_STORE_CONNECT_KEY_ID APP_STORE_CONNECT_PRIVATE_KEY; do
  [[ -n "${!name:-}" ]] || { echo "::error::Missing secret $name"; exit 1; }
done
[[ "$APP_STORE_CONNECT_KEY_ID" =~ ^[A-Za-z0-9]+$ ]] || { echo "::error::Invalid App Store Connect key ID."; exit 1; }
rm -rf artifacts/ios
mkdir -p "$SIGNING_DIR" artifacts/ios
# Only this folder is private. A stricter umask would also end up in the permissions of the app itself.
chmod 700 "$SIGNING_DIR"

# Checks the app at Apple and chooses a build number above every existing one. Fails before the long build.
python3 "$SCRIPTS/release.py" version "$SIGNING_DIR/version.env"
source "$SIGNING_DIR/version.env"
bash "$SCRIPTS/ios-signing.sh"
source "$SIGNING_DIR/identity.env"

install_dotnet
install_python
check_content
install_ios
dotnet publish src/Good.Puzzles.App/Good.Puzzles.App.csproj -f net11.0-ios -c Release \
  -p:RuntimeIdentifier=ios-arm64 -p:ArchiveOnBuild=true -p:BuildIpa=true \
  "-p:ApplicationVersion=$APP_BUILD_NUMBER" \
  "-p:CodesignKey=$SIGNING_IDENTITY" "-p:CodesignProvision=$PROFILE_UUID" \
  "-p:CodesignKeychain=$SIGNING_DIR/signing.keychain-db"
python3 "$SCRIPTS/release.py" verify-ipa

export API_PRIVATE_KEYS_DIR="$SIGNING_DIR/private_keys"
mkdir -p "$API_PRIVATE_KEYS_DIR"
key="$API_PRIVATE_KEYS_DIR/AuthKey_${APP_STORE_CONNECT_KEY_ID}.p8"
printf '%s\n' "$APP_STORE_CONNECT_PRIVATE_KEY" | tr -d '\r' > "$key"
openssl pkey -in "$key" -noout
xcrun altool --upload-app --type ios --file artifacts/ios/GoodPuzzles.ipa \
  --apiKey "$APP_STORE_CONNECT_KEY_ID" --apiIssuer "$APP_STORE_CONNECT_ISSUER_ID" \
  --output-format json > "$SIGNING_DIR/receipt.json" || { python3 "$SCRIPTS/release.py" upload-errors; exit 1; }
rm -f "$key"
python3 "$SCRIPTS/release.py" delivery

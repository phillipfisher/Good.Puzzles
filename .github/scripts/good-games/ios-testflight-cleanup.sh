#!/usr/bin/env bash
# Removes only what ios-signing.sh and the upload added. Safe to run twice and after any failure.
source .github/scripts/good-games/common.sh
[[ -d "$SIGNING_DIR" ]] || exit 0
if [[ -f "$SIGNING_DIR/added-profiles.txt" ]]; then
  while IFS= read -r profile; do
    if [[ "$profile" == *.mobileprovision ]]; then rm -f "$profile"; fi
  done < "$SIGNING_DIR/added-profiles.txt"
fi
if [[ -f "$SIGNING_DIR/keychains.txt" ]]; then
  keychains=()
  while IFS= read -r line; do
    line="${line#"${line%%[![:space:]]*}"}"; line="${line#\"}"; line="${line%\"}"
    if [[ -n "$line" ]]; then keychains+=("$line"); fi
  done < "$SIGNING_DIR/keychains.txt"
  if [[ ${#keychains[@]} -gt 0 ]]; then security list-keychains -d user -s "${keychains[@]}"; fi
fi
if [[ -f "$SIGNING_DIR/signing.keychain-db" ]]; then
  security delete-keychain "$SIGNING_DIR/signing.keychain-db" || rm -f "$SIGNING_DIR/signing.keychain-db"
fi
rm -rf "$SIGNING_DIR" "$TEMP_ROOT/goodpuzzles-ipa-check"
echo "Temporary signing material removed."

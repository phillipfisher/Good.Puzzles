#!/usr/bin/env bash
# A preview unless APPLY_CHANGES is true. Never submits for review and never releases.
set -euo pipefail
scripts=.github/scripts/good-games
mode=preview
if [[ "${APPLY_CHANGES:-false}" == true ]]; then mode=apply; fi
if [[ "${UPLOAD_SCREENSHOTS:-false}" == true && "$mode" != apply ]]; then
  echo "::error::Uploading screenshots requires apply_changes."; exit 1
fi
if [[ "${UPLOAD_SCREENSHOTS:-false}" == true ]]; then python3 "$scripts/screenshots.py" validate; fi
# The media slots are checked before the first change.
if [[ "${UPLOAD_SCREENSHOTS:-false}" == true ]]; then python3 "$scripts/screenshots.py" preview; fi
python3 "$scripts/listing.py" "$mode"
if [[ "${UPLOAD_SCREENSHOTS:-false}" == true ]]; then python3 "$scripts/screenshots.py" apply; fi

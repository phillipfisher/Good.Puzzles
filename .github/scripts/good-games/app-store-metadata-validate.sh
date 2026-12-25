#!/usr/bin/env bash
# Needs no Apple credentials and no network.
set -euo pipefail
scripts=.github/scripts/good-games
python3 -m unittest discover -s "$scripts/tests" -p 'test_*.py'
python3 "$scripts/listing.py" validate
if [[ "${UPLOAD_SCREENSHOTS:-false}" == true ]]; then
  python3 "$scripts/screenshots.py" validate
fi

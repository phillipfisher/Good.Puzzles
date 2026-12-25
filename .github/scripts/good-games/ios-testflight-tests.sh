#!/usr/bin/env bash
# Tests the exact source that will be released.
source .github/scripts/good-games/common.sh
python3 "$SCRIPTS/release.py" check-source
install_dotnet
install_python
check_content
"$PYTHON" -m unittest discover -s "$SCRIPTS/tests" -p 'test_*.py'
dotnet test --project tests/Good.Puzzles.Tests -c Release

#!/usr/bin/env bash
# Shared by the adapters. Source it from the repository root.
set -euo pipefail
export APP_BUNDLE_ID=com.phillipfisher.goodpuzzles
export APPLE_TEAM_ID=567HC2Y925
export APP_GROUP_ID=group.com.phillipfisher.goodgames
export DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=true
export SCRIPTS=.github/scripts/good-games
TEMP_ROOT="${RUNNER_TEMP:?RUNNER_TEMP is required}"
export SIGNING_DIR="$TEMP_ROOT/goodpuzzles-signing"

# The exact SDK of global.json, checked against Microsoft's published SHA-512.
install_dotnet() {
  local version=11.0.101 rid hash archive
  grep -q "\"version\": \"$version\"" global.json || { echo "::error::global.json changed; update the SDK version and hashes in common.sh"; return 1; }
  case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) rid=linux-x64; hash=295c0ef8402bc44557afca3ec502aae5cff0fd3b0311e3aa617b15b04d5346bec039012c109fc27f116ab4db2b96f3af0846d72b38dfc5fd7d1aa2c0fc2d6c06 ;;
    Darwin-arm64) rid=osx-arm64; hash=17157f56307df0688f6c9fc0d1ef7904288b7c61b61a05c7cd046056aa22ba6421ab4b2f8dd9ad5baba7a4292e80f4a92e0f028c6c57b62d6853d285b5fdfbd1 ;;
    *) echo "::error::Unsupported runner $(uname -sm)"; return 1 ;;
  esac
  archive="$TEMP_ROOT/dotnet-sdk.tar.gz"
  curl --fail --silent --show-error --location --retry 3 -o "$archive" \
    "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/dotnet-sdk-$version-$rid.tar.gz"
  echo "$hash  $archive" | shasum -a 512 -c -
  export DOTNET_ROOT="$TEMP_ROOT/dotnet"
  mkdir -p "$DOTNET_ROOT"
  tar -xzf "$archive" -C "$DOTNET_ROOT"
  rm -f "$archive"
  export PATH="$DOTNET_ROOT:$PATH"
  dotnet --version
}

# A private Python environment with the tools of the pinned content repository.
install_python() {
  python3 -m venv "$TEMP_ROOT/goodpuzzles-python"
  PYTHON="$TEMP_ROOT/goodpuzzles-python/bin/python"
  export PYTHON
}

# The app carries the reviewed content as committed files. This proves that they are the pinned ones.
check_content() {
  local commit
  commit=$("$PYTHON" -c 'import json;print(json.load(open("eng/content.lock.json"))["commit"])')
  git init --quiet .content-source
  git -C .content-source config core.autocrlf false
  git -C .content-source fetch --quiet --depth 1 https://github.com/phillipfisher/Good.Puzzles.Content.git "$commit"
  git -C .content-source checkout --quiet --detach FETCH_HEAD
  "$PYTHON" -m pip install --quiet -r .content-source/requirements.txt
  (cd .content-source && "$PYTHON" tools/content.py validate)
  "$PYTHON" eng/check_content.py .content-source
  (cd packages && shasum -a 256 -c SHA256SUMS)
}

# The iOS workload and the Xcode it was built for. Android is needed to restore the project.
install_ios() {
  local ios xcode
  dotnet workload install maui-ios maui-android
  ios=$(ls -d "$DOTNET_ROOT"/packs/Microsoft.iOS.Sdk.net11.0_* | sed 's/.*_//' | sort -V | tail -n 1)
  xcode="/Applications/Xcode_${ios}.app"
  if [[ ! -d "$xcode" ]]; then
    echo "::error::iOS workload $ios needs $xcode"; ls -d /Applications/Xcode*.app; return 1
  fi
  # For this job only; the runner's selected Xcode stays as it is.
  export DEVELOPER_DIR="$xcode/Contents/Developer"
  xcodebuild -version
}

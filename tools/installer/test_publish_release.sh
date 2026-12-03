#!/usr/bin/env bash
set -euo pipefail

publisher=$(cd "$(dirname "$0")" && pwd)/publish-release.sh
fixture=$(mktemp -d)
trap 'rm -rf -- "$fixture"' EXIT
export fixture GITHUB_REF_NAME=v1.2.3-beta.1 GITHUB_SHA=0123456789012345678901234567890123456789
export GITHUB_REPOSITORY=Fixture/CanDoItAll GITHUB_SERVER_URL=https://example.invalid
mkdir "$fixture/assets" "$fixture/input"
cd "$fixture/input"
archive=CanDoItAll-1.2.3-beta.1-linux-amd64.tar.gz
printf 'setup' > CanDoItAll.InstanceManager-win-Setup.exe
printf 'portable' > CanDoItAll.InstanceManager-win-Portable.zip
sha256sum CanDoItAll.InstanceManager-* | awk '{ printf "%s  %s\r\n", toupper($1), $2 }' > SHA256SUMS.txt
printf original-image > "$archive"
sha256sum "$archive" > "$archive.sha256"

# Fake only the two external services. The publisher still verifies actual
# checksums and consumes the release JSON, filesystem and process exit codes.
gh() {
  case "$2" in
    view)
      [[ -f "$fixture/draft" ]] || return 1
      local names
      names=$(find "$fixture/assets" -type f -printf '%f\n' | jq -Rn '[inputs | {name: ., state: "uploaded"}]')
      jq -n --argjson draft "$(cat "$fixture/draft")" --argjson assets "$names" --arg sha "$GITHUB_SHA" \
        '{isDraft:$draft,assets:$assets,targetCommitish:$sha}'
      ;;
    create) echo true > "$fixture/draft" ;;
    upload)
      shift 3
      while [[ "$1" != --clobber ]]; do cp "$1" "$fixture/assets/"; shift; done
      ;;
    download)
      local out=$5
      mkdir -p "$out"
      shift 5
      while (( $# )); do cp "$fixture/assets/$2" "$out/"; shift 2; done
      ;;
    edit) echo false > "$fixture/draft" ;;
    *) return 64 ;;
  esac
}
docker() {
  case "$1" in
    load) cp "$3" "$fixture/loaded" ;;
    image)
      if [[ "$4" == '{{.Id}}' ]]; then
        printf 'sha256:%s\n' "$(sha256sum "$fixture/loaded" | cut -d' ' -f1)"
      else
        echo "linux/amd64 1.2.3-beta.1 $GITHUB_SHA"
      fi
      ;;
    pull)
      if [[ ! -f "$fixture/package" ]]; then echo denied >&2; return 1; fi
      if [[ ! -f "$fixture/version" ]]; then echo 'manifest unknown' >&2; return 1; fi
      cp "$fixture/version" "$fixture/loaded"
      ;;
    tag) [[ "$3" == *:image-* ]] ;;
    push)
      if [[ "$2" == *:image-* ]]; then touch "$fixture/package"; return; fi
      [[ ! -f "$fixture/interrupt" ]] || return 1
      cp "$fixture/loaded" "$fixture/version"
      ;;
    *) return 64 ;;
  esac
}
export -f gh docker

touch "$fixture/interrupt"
if bash "$publisher" .; then exit 1; fi
test "$(cat "$fixture/draft")" = true
test -f "$fixture/package"
rm "$fixture/interrupt"
printf rebuilt-image > "$archive"
sha256sum "$archive" > "$archive.sha256"
bash "$publisher" .
test "$(cat "$fixture/draft")" = false
test "$(cat "$fixture/version")" = original-image
bash "$publisher" .
test "$(cat "$fixture/assets/$archive")" = original-image

printf another-image > "$fixture/version"
if bash "$publisher" .; then exit 1; fi
test "$(cat "$fixture/version")" = another-image
cp "$fixture/assets/$archive" "$fixture/version"
printf corrupt > "$fixture/assets/$archive"
if bash "$publisher" .; then exit 1; fi
printf 'Release creation, interrupted draft recovery, immutable rerun and corruption checks passed.\n'

#!/usr/bin/env bash
set -euo pipefail

cd "$1"
tag=${GITHUB_REF_NAME:?}
version=${tag#v}
image="ghcr.io/${GITHUB_REPOSITORY,,}:$version"
archive="CanDoItAll-$version-linux-amd64.tar.gz"
windows=(CanDoItAll.InstanceManager-win-Setup.exe CanDoItAll.InstanceManager-win-Portable.zip SHA256SUMS.txt)
flags=(--latest)
if [[ "$tag" == *-* ]]; then flags=(--prerelease --latest=false); fi

verify_windows() (
  cd "$1"
  manifest=$(sed 's/\r$//' SHA256SUMS.txt)
  required=$(printf '%s\n' "${windows[@]:0:2}" | sort)
  test "$(sed -E 's/^[[:xdigit:]]{64}  //' <<< "$manifest" | sort)" = "$required"
  sha256sum --check --strict - <<< "$manifest"
)

verify_windows .
draft=true
docker_dir=.
if existing=$(gh release view "$tag" --json isDraft,targetCommitish,assets); then
  test "$(jq -r .targetCommitish <<< "$existing")" = "$GITHUB_SHA"
  draft=$(jq -r .isDraft <<< "$existing")
  if [[ "$draft" == false ]]; then
    gh release download "$tag" --dir published --pattern "${windows[0]}" --pattern "${windows[1]}" --pattern SHA256SUMS.txt
    verify_windows published
  fi
  # Once both Docker assets have been staged, retries use those exact bytes.
  # Partial draft uploads can be replaced before any registry publication.
  if [[ "$draft" == false ]] || jq -e --arg a "$archive" \
      '([.assets[] | select(.state == "uploaded") | .name] | contains([$a, ($a + ".sha256")]))' <<< "$existing" > /dev/null; then
    gh release download "$tag" --dir published --pattern "$archive" --pattern "$archive.sha256"
    docker_dir=published
  fi
else
  gh release create "$tag" --verify-tag --draft "${flags[@]}" --target "$GITHUB_SHA" \
    --title "CanDoItAll $tag" \
    --notes "Windows x64: verify the unsigned installer or portable ZIP against SHA256SUMS.txt. Linux/amd64: verify $archive against its .sha256 file, then import it with docker load. The same image is at $image. [Container instructions]($GITHUB_SERVER_URL/$GITHUB_REPOSITORY/blob/$tag/docs/operations/containers.md). Commit: $GITHUB_SHA."
fi

(
  cd "$docker_dir"
  sha256sum "$archive" | cmp - "$archive.sha256"
  docker load --input "$archive"
)
identity=$(docker image inspect --format '{{.Os}}/{{.Architecture}} {{index .Config.Labels "org.opencontainers.image.version"}} {{index .Config.Labels "org.opencontainers.image.revision"}}' "$image")
if [[ "$identity" != "linux/amd64 $version $GITHUB_SHA" ]]; then
  echo "Unexpected image platform, version or revision: $identity" >&2
  exit 1
fi
image_id=$(docker image inspect --format '{{.Id}}' "$image")

if [[ "$draft" == true ]]; then
  gh release upload "$tag" "${windows[@]}" --clobber
  if [[ "$docker_dir" == . ]]; then
    gh release upload "$tag" "$archive" "$archive.sha256" --clobber
  fi
fi

# GHCR may deny the first pull before the package exists. Publishing the image
# by its config digest establishes the package without changing any version tag.
registry_has_version=false
if pull_output=$(docker pull "$image" 2>&1); then
  registry_has_version=true
elif [[ "$pull_output" == *"denied"* || "$pull_output" == *"unauthorized"* ]]; then
  by_content="${image%:*}:image-${image_id#sha256:}"
  docker tag "$image_id" "$by_content"
  docker push "$by_content"
  if pull_output=$(docker pull "$image" 2>&1); then registry_has_version=true; fi
fi
if [[ "$registry_has_version" == true ]]; then
  if [[ $(docker image inspect --format '{{.Id}}' "$image") != "$image_id" ]]; then
    echo "The registry already has another image for $image." >&2
    exit 1
  fi
elif [[ "$pull_output" == *"manifest unknown"* || "$pull_output" == *"name unknown"* || "$pull_output" == *"$image: not found"* ]]; then
  docker push "$image"
else
  echo "$pull_output" >&2
  exit 1
fi

if [[ "$draft" == true ]]; then
  gh release edit "$tag" --draft=false "${flags[@]}"
fi

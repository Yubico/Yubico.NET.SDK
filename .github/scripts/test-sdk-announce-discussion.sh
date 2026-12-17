#!/usr/bin/env bash
set -euo pipefail

# Exercise the release script without network access or a GitHub token.
export GITHUB_REPOSITORY=Yubico/Yubico.NET.SDK
export YUBIKIT_VERSION_PREFIX=2.0.0
expected_version=2.0.0-beta.2
expected_title='YubiKit for .NET 2.0 (2.0.0-beta.2)'
gh() {
  case "$*" in
    'release view '*)
      [[ "$3" == "$expected_version" ]] || return 1
      echo "Release-specific notice and install command --version $3" ;;
    *discussionCategory*) echo 'repo category' ;;
    *'discussions('*)
      [[ "$*" == *--paginate* ]] || return 1
      while [[ $# -gt 0 && $1 != --jq ]]; do shift; done
      jq -r "${2:?missing filter}" <<'EOF'
{"data":{"repository":{"discussions":{"nodes":[{"title":"YubiKit (2.0.0-beta.10)","url":"decoy"}]}}}}
{"data":{"repository":{"discussions":{"nodes":[{"title":"YubiKit for .NET 2.0 - First public beta (2.0.0-beta.1)","url":"discussion-870"},{"title":"2.0.0-beta.3","url":"exact"}]}}}}
EOF
      ;;
    *createDiscussion*)
      [[ "$*" == *"title=$expected_title"* && "$*" == *"Release-specific notice and install command --version $expected_version"* &&
        "$*" == *"/releases/tag/$expected_version"* ]] || return 1
      echo 'Posted announcement: test' ;;
    *) return 1 ;;
  esac
}
announce() (
  # shellcheck source=.github/scripts/sdk-announce-discussion.sh
  source "$(dirname "$0")/sdk-announce-discussion.sh" "$1"
)
announce 2.0.0-beta.1 | grep -Fx 'Announcement for 2.0.0-beta.1 already exists: discussion-870'
announce 2.0.0-beta.3 | grep -Fx 'Announcement for 2.0.0-beta.3 already exists: exact'
announce 2.0.0-beta.2 | grep -F 'Posted announcement:'

YUBIKIT_VERSION_PREFIX=13.4.7
expected_version=13.4.7-beta.2
expected_title='YubiKit for .NET 13.4 (13.4.7-beta.2)'
announce "$expected_version" | grep -F 'Posted announcement:'

reject() {
  local output
  if output=$(announce "$1" 2>&1); then
    echo "Unexpectedly accepted $1" >&2
    return 1
  fi
  grep -Fx "$2" <<<"$output"
}

reject 2.0.0-beta.1 'Expected 13.4.7-beta.N'
reject 13x4x7-beta.2 'Expected 13.4.7-beta.N'
reject 13.4.7-beta.01 'Expected 13.4.7-beta.N'
unset YUBIKIT_VERSION_PREFIX
reject "$expected_version" 'Set YUBIKIT_VERSION_PREFIX to the repository version prefix (major.minor.patch).'
YUBIKIT_VERSION_PREFIX=13.04.7
reject 13.04.7-beta.2 'Set YUBIKIT_VERSION_PREFIX to the repository version prefix (major.minor.patch).'

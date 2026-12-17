#!/usr/bin/env bash
set -euo pipefail

# Exercise the release script without network access or a GitHub token.
export GITHUB_REPOSITORY=Yubico/Yubico.NET.SDK
gh() {
  case "$*" in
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
      [[ "$*" == *'--version 2.0.0-beta.2'* && "$*" == *'/releases/tag/2.0.0-beta.2'* ]] || return 1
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

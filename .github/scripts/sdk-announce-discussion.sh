#!/usr/bin/env bash
# GraphQL variables belong to the query, not to Bash.
# shellcheck disable=SC2016
# Copyright 2026 Yubico AB
#
# Licensed under the Apache License, Version 2.0 (the "License");
# you may not use this file except in compliance with the License.
# You may obtain a copy of the License at
#
#     http://www.apache.org/licenses/LICENSE-2.0
#
# Unless required by applicable law or agreed to in writing, software
# distributed under the License is distributed on an "AS IS" BASIS,
# WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
# See the License for the specific language governing permissions and
# limitations under the License.

# A retry after publication must not create another announcement for the same beta.
# Usage: sdk-announce-discussion.sh <version>
# Requires GH_TOKEN, GITHUB_REPOSITORY, and YUBIKIT_VERSION_PREFIX.
set -euo pipefail

version=${1:-}
prefix=${YUBIKIT_VERSION_PREFIX:-}
if ! [[ "$prefix" =~ ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$ ]]; then
  echo 'Set YUBIKIT_VERSION_PREFIX to the repository version prefix (major.minor.patch).' >&2
  exit 1
fi
[[ "$version" =~ ^"$prefix"-beta\.[1-9][0-9]*$ ]] || { echo "Expected $prefix-beta.N" >&2; exit 1; }
category=announcements
owner=${GITHUB_REPOSITORY%/*}
name=${GITHUB_REPOSITORY#*/}

ids=$(gh api graphql -f owner="$owner" -f name="$name" -f category="$category" -f query='
  query($owner: String!, $name: String!, $category: String!) {
    repository(owner: $owner, name: $name) {
      id
      discussionCategory(slug: $category) { id }
    }
  }' --jq '.data.repository | "\(.id) \(.discussionCategory.id)"')
read -r repository_id category_id <<<"$ids"
if [[ -z "$category_id" || "$category_id" == null ]]; then
  echo 'Could not find the Announcements category.' >&2
  exit 1
fi

existing=$(gh api graphql --paginate -f owner="$owner" -f name="$name" -f category="$category_id" -f query='
  query($owner: String!, $name: String!, $category: ID!, $endCursor: String) {
    repository(owner: $owner, name: $name) {
      discussions(first: 100, after: $endCursor, categoryId: $category, orderBy: {field: CREATED_AT, direction: DESC}) {
        pageInfo { hasNextPage endCursor }
        nodes { title url }
      }
    }
  }' --jq ".data.repository.discussions.nodes[] | select(.title == \"$version\" or (.title | endswith(\"($version)\"))) | .url")

if [ -n "$existing" ]; then
  echo "Announcement for $version already exists: $existing"
  exit 0
fi

title="YubiKit for .NET ${prefix%.*} ($version)"
notes=$(gh release view "$version" --repo "$GITHUB_REPOSITORY" --json body --jq '.body')
[[ -n "$notes" ]] || { echo 'The published release has no notes.' >&2; exit 1; }
body=$(cat <<EOF
YubiKit for .NET \`$version\` is available on [nuget.org](https://www.nuget.org/packages?q=Yubico.YubiKit).

$notes

[Release notes](https://github.com/$GITHUB_REPOSITORY/releases/tag/$version) · [Migration guide](https://github.com/$GITHUB_REPOSITORY/blob/$version/docs/migration/v1-to-v2.md)

Please share your feedback and questions in this discussion.
EOF
)

gh api graphql -f repository="$repository_id" -f category="$category_id" -f title="$title" -f body="$body" -f query='
  mutation($repository: ID!, $category: ID!, $title: String!, $body: String!) {
    createDiscussion(input: {repositoryId: $repository, categoryId: $category, title: $title, body: $body}) {
      discussion { url }
    }
  }' --jq '"Posted announcement: \(.data.createDiscussion.discussion.url)"'

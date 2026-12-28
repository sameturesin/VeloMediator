#!/usr/bin/env bash
# Fails unless the GitHub environment of the publish job asks somebody for approval. Without that rule a tag would publish at once.
set -euo pipefail
reviewers=$(gh api "repos/$GITHUB_REPOSITORY/environments/${1:-nuget}" --jq '[.protection_rules[]? | select(.type == "required_reviewers") | .reviewers | length] | add // 0') || {
  echo "::error::The environment '${1:-nuget}' does not exist or cannot be read. Create it under Settings > Environments."; exit 1; }
[ "$reviewers" -gt 0 ] || { echo "::error::The environment '${1:-nuget}' has no required reviewer, so nobody would approve the release."; exit 1; }
echo "The environment '${1:-nuget}' has $reviewers required reviewer(s)"

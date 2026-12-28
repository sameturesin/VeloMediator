#!/usr/bin/env bash
# Prints the section of CHANGELOG.md for one version, and fails when there is none.
set -euo pipefail
notes=$(awk -v v="$1" '/^## /{on = ($2 == v); next} on' "$(dirname "$0")/../CHANGELOG.md")
[ -n "${notes//[[:space:]]/}" ] || { echo "CHANGELOG.md has no section for $1" >&2; exit 1; }
echo "$notes"

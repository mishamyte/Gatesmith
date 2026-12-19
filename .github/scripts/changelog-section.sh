#!/usr/bin/env bash
# Prints one section of CHANGELOG.md, which holds the release notes: the lines under its heading `## [<name>]` up to the
# next `## ` heading, without the blank lines before them or the link definitions at the end of the file. A bullet
# wrapped over several lines comes out as one, as GitHub shows each line break of release notes as a break. Exits with
# 1, printing nothing, when the section is missing or empty.
#
# Usage: changelog-section.sh <name> [changelog]   (name: a version such as 0.1.0, or Unreleased; changelog: default
#        CHANGELOG.md in the repository)
set -euo pipefail

name=${1:?Usage: changelog-section.sh <name> [changelog]}
file=${2:-$(dirname "${BASH_SOURCE[0]}")/../../CHANGELOG.md}

section=$(awk -v heading="## [$name]" '
    index($0, heading) == 1 { on = 1; next }
    /^## / { on = 0 }
    on && !/^\[[^]]*\]: / { print }
' "$file" | sed '/./,$!d' | awk '
    # An indented line that does not start a nested item continues the line before it.
    /^ +[^ ]/ && !/^ +([-*+]|[0-9]+\.) / && have && last != "" { sub(/^ +/, ""); last = last " " $0; next }
    have { print last }
    { last = $0; have = 1 }
    END { if (have) print last }
')
[[ -n $section ]] || exit 1
printf '%s\n' "$section"

#!/bin/sh
# Runs the published Linux binary inside a clean ubuntu:24.04, which has no libicu:
# --version, install, a hook and uninstall must work. Usage: test-without-icu.sh <binary> <version>
set -eu
if ls /usr/lib/*/libicu* /usr/lib/libicu* >/dev/null 2>&1; then
  echo "libicu is installed here; this test needs a system without it." >&2
  exit 1
fi
sh "$(dirname "$0")/test-binary.sh" "$@"
echo "It ran without libicu."

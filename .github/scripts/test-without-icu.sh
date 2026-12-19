#!/bin/sh
# Runs the published Linux binary inside a clean ubuntu:24.04, which has no libicu:
# --version, install, a hook and uninstall must work. Usage: test-without-icu.sh <binary> <version>
set -eu
exe="$1"
version="$2"
if ls /usr/lib/*/libicu* /usr/lib/libicu* >/dev/null 2>&1; then
  echo "libicu is installed here; this test needs a system without it." >&2
  exit 1
fi
out="$("$exe" --version)"
if [ "$out" != "Datgly $version" ]; then
  echo "--version says '$out', expected 'Datgly $version'." >&2
  exit 1
fi
project="/tmp/my project"
mkdir -p "$project"
export DATGLY_HOME="/tmp/datgly home/.datgly"
export DATGLY_CLAUDE=none
"$exe" install --project "$project" --language es
installed="$DATGLY_HOME/bin/$version/datgly"
if [ ! -x "$installed" ]; then
  echo "install did not leave $installed able to run." >&2
  exit 1
fi
echo '{}' | "$installed" hook --project "$project"
"$installed" uninstall --project "$project"
echo "OK: Datgly $version runs without libicu."

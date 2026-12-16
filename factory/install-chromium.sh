#!/usr/bin/env bash
# Installs Playwright's Chromium for a browser test project, with the driver its Release build carries:
# bin/Release/<tfm>/.playwright, which holds Playwright's CLI (package/cli.js) and a Node binary for each OS and
# architecture (node/<os>-<arch>/node). The project's playwright.ps1 wraps the same driver, but needs PowerShell, which
# can fail to start where only the .NET SDK is installed. checks.sh --merge runs this before the browser tests.
#
#   factory/install-chromium.sh <project folder>
set -euo pipefail

if [[ $# -ne 1 ]]; then
	echo "usage: factory/install-chromium.sh <project folder>" >&2
	exit 2
fi
release="$1/bin/Release"

cli="$(find "$release" -path '*/.playwright/package/cli.js' -print -quit 2>/dev/null || true)"
if [[ -z "$cli" ]]; then
	echo "install-chromium.sh: no Playwright driver (.playwright/package/cli.js) under $release; build it first" >&2
	exit 1
fi

case "$(uname -s)" in
Linux) os=linux ;;
Darwin) os=darwin ;;
*)
	echo "install-chromium.sh: Playwright's driver has no Node for $(uname -s) here" >&2
	exit 1
	;;
esac
case "$(uname -m)" in
x86_64 | amd64) arch=x64 ;;
aarch64 | arm64) arch=arm64 ;;
*)
	echo "install-chromium.sh: Playwright's driver has no Node for $(uname -m) here" >&2
	exit 1
	;;
esac

node="$(dirname "$(dirname "$cli")")/node/$os-$arch/node"
if [[ ! -x "$node" ]]; then
	echo "install-chromium.sh: no Node for $os-$arch at $node" >&2
	exit 1
fi
"$node" "$cli" install chromium

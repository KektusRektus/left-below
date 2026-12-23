#!/bin/sh
# Builds the game (and with it the simulation and the base station). Run before a commit: fails on any error.
cd "$(dirname "$0")/../game" || exit 1
out=$(dotnet build --nologo -v q 2>&1) && exit 0
echo "$out" | grep -E " error " | sort -u
exit 1

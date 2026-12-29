#!/usr/bin/env bash
# Puts a file that the tests need at its place: get-test-tool.sh <file> <SHA-256 or SHA-512> <address>
# CI keeps the file between its runs. It is loaded only when it is missing or is not the file that is meant, so the
# server is not asked for the same file again and again. If the server says that it is asked too often, this waits,
# as long as the server asks for or longer each time, for up to ten minutes. If the server asks for more than that,
# it gives up at once. The checksum is checked every time.
set -euo pipefail
file=$1; expected=$2; address=$3
sum() { if [ "${#expected}" -eq 128 ]; then sha512sum < "$file"; else sha256sum < "$file"; fi | cut -d' ' -f1; }
if [ -f "$file" ] && [ "$(sum)" = "$expected" ]; then echo "${file##*/} was kept from an earlier run."; exit 0; fi
mkdir -p "$(dirname "$file")"; rm -f "$file"
curl --fail --silent --show-error --location --retry 9 --retry-connrefused --retry-max-time 600 --output "$file" "$address" || {
  code=$?; rm -f "$file"
  echo "::error::${file##*/} could not be loaded from $address (curl ended with $code). Run the failed jobs again later."
  exit 1
}
actual=$(sum)
if [ "$actual" != "$expected" ]; then
  rm -f "$file"
  echo "::error::${file##*/} from $address does not match its checksum. Got $actual"
  exit 1
fi
echo "${file##*/} was loaded from $address."

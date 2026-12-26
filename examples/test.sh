#!/usr/bin/env bash
# Signs through a running example application, without a browser: examples/test.sh http://localhost:3000
# The emulator must be running and its certificates must be in examples/certs.
set -Eeuo pipefail
trap 'echo "Failed at line $LINENO" >&2' ERR
app=$1
emulator() { curl -sS --fail-with-body --cacert "$(dirname "$0")/certs/ca.crt" "$@"; }

run() { # outcome, expected text
  local address id state answer
  address=$(curl -sS -o /dev/null -w '%{redirect_url}' --data-urlencode 'text=Hello' "$app/sign")
  id=$(sed -E 's|^https://[^/]+/([0-9a-f]{32}).*|\1|' <<<"$address")
  state=$(sed -E 's|.*[?&]RelayState=([^&]+).*|\1|i' <<<"$address")
  emulator -o /dev/null --json "{\"outcome\": \"$1\"}" "https://127.0.0.1:8444/_emulator/requests/$id/complete"
  answer=$(emulator -L "$address")
  grep -q "action=\"$app/callback\"" <<<"$answer"
  answer=$(curl -sS -d "RequestID=$id" -d "RelayState=$state" "$app/callback")
  grep -q "$2" <<<"$answer" || { echo "$1: unexpected answer: $answer" >&2; exit 1; }
  echo "$1: ok"
}

curl -sS --retry 20 --retry-delay 1 --retry-connrefused -o /dev/null "$app"
run Success 'The signature is valid'
run Cancelled 'Not signed: Failure'

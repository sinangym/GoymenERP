#!/usr/bin/env bash
# GOV-D26 GPT sub-agent runner (Codex CLI with Sinan's ChatGPT login).
# GPT runs as the unprivileged user "codexgpt" with a cleaned environment, on a `git archive` copy of one commit,
# so it can read the repository but not the session's tokens (root-only files, /proc/*/environ, env variables).
#
#   gpt.sh setup                          once per container (as root): Codex CLI, user, CA bundle copy
#   gpt.sh login                          run in the background; the log shows the URL and code for Sinan
#   gpt.sh status                         login status
#   gpt.sh run <model> <effort> <commit> <out.md> "<brief>"
#                                         e.g. gpt.sh run gpt-6.2-sol low HEAD "$SCRATCH/out_scan.md" "List ..."
#   gpt.sh review <model> <effort> <base> <head> <out.md> "<brief>"
#                                         like run on <head>, plus PR.diff (git diff <base>...<head>) in the copy
set -euo pipefail

GPT_USER=codexgpt
GPT_HOME=/home/$GPT_USER
GPT_CA=$GPT_HOME/ca-bundle.crt
CODEX_VERSION=0.177.4

gpt_env() {
  ENVARGS=(HOME="$GPT_HOME" USER="$GPT_USER" PATH="$PATH" LANG="${LANG:-C.UTF-8}"
    SSL_CERT_FILE="$GPT_CA" NODE_EXTRA_CA_CERTS="$GPT_CA" REQUESTS_CA_BUNDLE="$GPT_CA" CURL_CA_BUNDLE="$GPT_CA")
  local v
  for v in HTTPS_PROXY HTTP_PROXY NO_PROXY https_proxy http_proxy no_proxy; do
    case "${!v:-}" in
      "") ;;
      *://*@*) echo "skip $v: contains credentials" >&2 ;;
      *) ENVARGS+=("$v=${!v}") ;;
    esac
  done
}

as_gpt() {
  gpt_env
  runuser -u "$GPT_USER" -- env -i "${ENVARGS[@]}" "$@"
}

case "${1:-}" in
  setup)
    command -v codex >/dev/null || npm i -g "@openai/codex@$CODEX_VERSION" >/dev/null
    id "$GPT_USER" >/dev/null 2>&1 || useradd -m -s /bin/bash "$GPT_USER"
    src="${SSL_CERT_FILE:-/etc/ssl/certs/ca-certificates.crt}"
    install -m 644 "$src" "$GPT_CA"   # public CA certificates only, no key
    if grep -qi 'PRIVATE KEY' "$GPT_CA"; then echo "CA bundle contains a key; abort" >&2; rm -f "$GPT_CA"; exit 1; fi
    echo "ready: $(codex --version)"
    ;;
  login)
    as_gpt codex login --device-auth
    ;;
  status)
    as_gpt codex login status
    ;;
  run|review)
    base=""
    if [ "$1" = review ]; then
      [ $# -eq 7 ] || { echo "usage: gpt.sh review <model> <effort> <base> <head> <out.md> \"<brief>\"" >&2; exit 2; }
      model=$2; effort=$3; base=$4; commit=$5; out=$6; brief=$7
    else
      [ $# -eq 6 ] || { echo "usage: gpt.sh run <model> <effort> <commit> <out.md> \"<brief>\"" >&2; exit 2; }
      model=$2; effort=$3; commit=$4; out=$5; brief=$6
    fi
    repo=$(git rev-parse --show-toplevel)
    sha=$(git -C "$repo" rev-parse --verify "$commit^{commit}")
    work=$(mktemp -d /tmp/gptwork.XXXXXX)
    chmod 755 "$work"
    git -C "$repo" archive "$sha" | tar -x -C "$work"
    if [ -n "$base" ]; then
      base_sha=$(git -C "$repo" rev-parse --verify "$base^{commit}")
      git -C "$repo" diff "$base_sha...$sha" > "$work/PR.diff"
    fi
    chown -R "$GPT_USER:$GPT_USER" "$work"
    status=0
    as_gpt codex exec -m "$model" -c "model_reasoning_effort=$effort" -s read-only --ephemeral --skip-git-repo-check \
      -C "$work" -o "$work/.gpt_out.md" "$brief" < /dev/null > "$work/.gpt_run.log" 2>&1 || status=$?
    [ -f "$work/.gpt_out.md" ] && cp "$work/.gpt_out.md" "$out"
    echo "commit=$sha model=$model effort=$effort exit=$status out=$out log=$work/.gpt_run.log"
    exit "$status"
    ;;
  *)
    sed -n '2,14p' "$0"
    exit 2
    ;;
esac

#!/usr/bin/env bash
# GOV-D26 GPT sub-agent runner (Codex CLI with Sinan's ChatGPT login).
# GPT runs as the unprivileged user "codexgpt" with a cleaned environment, on a `git archive` copy of one commit,
# so it can read the repository but not the session's tokens (root-only files, /proc/*/environ, env variables).
# `-s read-only` is load-bearing: inside it GPT's commands have no network. The local agent proxy adds the session's
# GitHub authority for any local user, so never run GPT with network access (danger-full-access, workspace-write
# with network, or a bypass flag). GPT can read its own ChatGPT login (~codexgpt/.codex/auth.json), so its answer and
# log are released only after a secret check (exit 3 = withheld).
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

# Exit 0 if no file contains a value from codexgpt's ChatGPT login or a known token shape. Prints nothing secret.
secret_check() {
  python3 -I -S - "$GPT_HOME/.codex/auth.json" "$@" <<'PY'
import json, re, sys
vals = set()
def walk(x):
    if isinstance(x, dict):
        for v in x.values(): walk(v)
    elif isinstance(x, list):
        for v in x: walk(v)
    elif isinstance(x, str) and len(x) >= 16:
        vals.add(x); vals.update(p for p in x.split('.') if len(p) >= 16)
try:
    walk(json.load(open(sys.argv[1])))
except OSError:
    pass
shapes = re.compile(r'eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}|\bsk-[A-Za-z0-9_-]{20,}|\bgh[pousr]_[A-Za-z0-9]{20,}'
                    r'|github_pat_[A-Za-z0-9_]{20,}|-----BEGIN [A-Z ]*PRIVATE KEY')
for path in sys.argv[2:]:
    text = open(path, errors='replace').read()
    if shapes.search(text) or any(v in text for v in vals):
        print('secret check: ' + path.rsplit('/', 1)[-1] + ' withheld', file=sys.stderr)
        sys.exit(3)
PY
}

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
    # check before publishing: public CA certificates only, never a key
    if grep -qi 'PRIVATE KEY' "$src"; then echo "CA bundle contains a key; abort" >&2; exit 1; fi
    install -m 644 "$src" "$GPT_CA"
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
    # Layout: $top (root, 711) holds run.log (root only) and two subdirectories:
    #   $work (the commit copy, handed to codexgpt) and $res (codexgpt's private output directory).
    # Root never writes into, or reads from, a path that the archive or codexgpt controls:
    # PR.diff is placed after removing any archived entry of that name, before codexgpt owns the copy,
    # and GPT's answer is read back as codexgpt, so a symlink there cannot expose root-only files.
    top=$(mktemp -d /tmp/gptwork.XXXXXX)
    trap 'rm -rf -- "$top"' EXIT   # rm does not follow symlinks; the copy and GPT's files go with it
    chmod 711 "$top"
    work=$top/repo
    res=$top/res
    mkdir -m 755 "$work"
    mkdir -m 700 "$res"
    git -C "$repo" archive "$sha" | tar -x -C "$work"
    if [ -n "$base" ]; then
      base_sha=$(git -C "$repo" rev-parse --verify "$base^{commit}")
      rm -f -- "$work/PR.diff"
      git -C "$repo" diff "$base_sha...$sha" > "$work/PR.diff"
    fi
    chown -R "$GPT_USER:$GPT_USER" "$work" "$res"
    status=0
    # `-c model_reasoning_effort` is marked deprecated in codex 0.177.4 but has no dedicated flag yet; re-check on upgrade.
    as_gpt codex exec -m "$model" -c "model_reasoning_effort=$effort" -s read-only --ephemeral --skip-git-repo-check \
      -C "$work" -o "$res/out.md" "$brief" < /dev/null > "$top/run.log" 2>&1 || status=$?
    if [ "$status" -eq 0 ]; then
      as_gpt cat -- "$res/out.md" > "$top/out.md" || status=$?
    else
      echo "codex failed; no output copied" >&2
    fi
    if [ "$status" -eq 0 ]; then
      if secret_check "$top/out.md" "$top/run.log"; then
        cp -- "$top/out.md" "$out"
        cp -- "$top/run.log" "$out.log"
      else
        status=3
      fi
    fi
    echo "commit=$sha model=$model effort=$effort exit=$status out=$out log=$out.log"
    exit "$status"
    ;;
  *)
    sed -n '2,14p' "$0"
    exit 2
    ;;
esac

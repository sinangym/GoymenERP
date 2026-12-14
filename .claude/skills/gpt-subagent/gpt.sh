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
#   gpt.sh logout                         sign GPT out (suspected leak of the ChatGPT login)
#   gpt.sh run <model> <effort> <commit> <out.md> "<brief>"
#                                         e.g. gpt.sh run gpt-6.2-sol low HEAD "$SCRATCH/out_scan.md" "List ..."
#   gpt.sh review <model> <effort> <base> <head> <out.md> "<brief>"
#                                         like run on <head>, plus PR.diff (git diff <base>...<head>) in the copy
#   exit: 0 answer released · 2 usage · 3 withheld by the secret check · 4 Codex failed
set -euo pipefail

GPT_USER=codexgpt
GPT_HOME=/home/$GPT_USER
GPT_CA=$GPT_HOME/ca-bundle.crt
CODEX_VERSION=0.177.4

# Exit 0 only if no file contains a value from codexgpt's ChatGPT login (also base64, hex, reversed, or split by
# whitespace/quotes), a known token shape, or a long opaque mixed string. Fails closed when the login file cannot be
# read. The login file is read as codexgpt (with a timeout), never by root. Prints nothing secret. A deterministic check cannot catch every transformation: the poster still reads the
# released text before posting (SKILL.md).
secret_check() {
  as_gpt timeout 10 cat -- "$GPT_HOME/.codex/auth.json" 2>/dev/null | python3 -I -S /dev/fd/3 "$@" 3<<'PY'
import base64, json, re, sys
vals = set()
def walk(x):
    if isinstance(x, dict):
        for v in x.values(): walk(v)
    elif isinstance(x, list):
        for v in x: walk(v)
    elif isinstance(x, str) and len(x) >= 16 and not re.match(r'https?://|\d{4}-\d\d-\d\dT', x):
        vals.add(x); vals.update(p for p in x.split('.') if len(p) >= 16)   # public URLs and timestamps skipped
try:
    walk(json.load(sys.stdin))
except (OSError, ValueError):
    print('secret check: login file unreadable; withheld', file=sys.stderr); sys.exit(3)
if not vals:
    print('secret check: no login values; withheld', file=sys.stderr); sys.exit(3)
variants = set()
for v in vals:
    raw = v.encode()
    variants.update({v, v[::-1], raw.hex()})
    for k in range(3):
        for enc in (base64.b64encode, base64.urlsafe_b64encode):
            variants.add(enc(raw[k:]).decode().rstrip('='))
windows = set()
for v in variants:
    windows.update(v[i:i + 24] for i in range(0, max(len(v) - 24, 0) + 1, 8))
shapes = re.compile(r'eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}|\bsk-[A-Za-z0-9_-]{20,}|\bgh[pousr]_[A-Za-z0-9]{20,}'
                    r'|github_pat_[A-Za-z0-9_]{20,}|-----BEGIN [A-Z ]*PRIVATE KEY')
def opaque(text):
    for m in re.finditer(r'[A-Za-z0-9+=]{40,}', text):
        t = m.group()
        if re.fullmatch(r'[0-9a-fA-F]+', t):
            continue
        if re.search('[a-z]', t) and re.search('[A-Z]', t) and len(re.findall('[0-9]', t)) >= 3:
            return True
    return False
for path in sys.argv[1:]:
    text = open(path, errors='replace').read()
    flat = re.sub('[\\s`"\'+,|\\\\]', '', text)
    if shapes.search(text) or opaque(text) or any(w in text or w in flat for w in windows):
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
  logout)
    as_gpt codex logout   # e.g. when a leak of the ChatGPT login is suspected; Sinan then signs in again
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
    # Layout: $top (root, 755) holds run.log (root only, 600) and two subdirectories:
    #   $work (the commit copy, handed to codexgpt) and $res (codexgpt's private output directory).
    # Root never writes into, or reads from, a path that the archive or codexgpt controls:
    # PR.diff is placed after removing any archived entry of that name, before codexgpt owns the copy,
    # and GPT's answer is read back as codexgpt, so a symlink there cannot expose root-only files.
    umask 077   # files root creates (run.log, out.md) stay root-only until the secret check passes
    top=$(mktemp -d /tmp/gptwork.XXXXXX)
    trap 'rm -rf -- "$top"' EXIT   # rm does not follow symlinks; the copy and GPT's files go with it
    chmod 755 "$top"   # listable, so repository tools that scan parent directories work; its files are 600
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
    codex_exit=0
    # `-c model_reasoning_effort` is marked deprecated in codex 0.177.4 but has no dedicated flag yet; re-check on upgrade.
    as_gpt codex exec -m "$model" -c "model_reasoning_effort=$effort" -s read-only --ephemeral --skip-git-repo-check \
      -C "$work" -o "$res/out.md" "$brief" < /dev/null > "$top/run.log" 2>&1 || codex_exit=$?
    # exit: 0 released · 2 usage · 3 withheld by the secret check · 4 Codex failed (log released if it passes the check)
    status=0
    if [ "$codex_exit" -eq 0 ] && as_gpt cat -- "$res/out.md" > "$top/out.md"; then
      if secret_check "$top/out.md" "$top/run.log"; then
        cp -- "$top/out.md" "$out"
        cp -- "$top/run.log" "$out.log"
      else
        status=3
      fi
    else
      status=4
      if secret_check "$top/run.log"; then cp -- "$top/run.log" "$out.log"; fi
    fi
    echo "commit=$sha model=$model effort=$effort codex_exit=$codex_exit exit=$status out=$out log=$out.log"
    exit "$status"
    ;;
  *)
    sed -n '/^# GOV-D26/,/^set -euo/{/^set -euo/!p}' "$0"
    exit 2
    ;;
esac

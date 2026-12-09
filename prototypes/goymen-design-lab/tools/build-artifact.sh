#!/usr/bin/env bash
# Lab'ı tek klasörlük, depodan bağımsız bir pakete çevirir (yayın/paylaşım için).
# Kullanım (depo kökünden): prototypes/goymen-design-lab/tools/build-artifact.sh <hedef-klasör>
# Hedef klasör yeni/boş olmalı. ERP'nin kendi IBM Plex dosyaları (SIL OFL 1.1) OFL.txt ile kopyalanır.
set -euo pipefail
LAB=prototypes/goymen-design-lab
FONTS=src/frontend/goymen-erp-web/src/assets/fonts
OUT=${1:?hedef klasör gerekli}
[ -e "$OUT" ] && [ -n "$(ls -A "$OUT")" ] && { echo "hedef boş değil: $OUT" >&2; exit 1; }
mkdir -p "$OUT/fonts"
cp -r "$LAB/index.html" "$LAB/css" "$LAB/js" "$OUT/"
for f in $(grep -o "IBMPlex[A-Za-z0-9-]*\.woff2" "$LAB/css/fonts.css" | sort -u) OFL.txt; do cp "$FONTS/$f" "$OUT/fonts/"; done
sed -i 's#\.\./\.\./\.\./src/frontend/goymen-erp-web/src/assets/fonts/#../fonts/#g' "$OUT/css/fonts.css"
echo "paket hazır: $OUT"

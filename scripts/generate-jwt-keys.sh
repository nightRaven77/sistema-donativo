#!/usr/bin/env bash
set -euo pipefail

OUT_DIR="${1:-./secrets/jwt}"
mkdir -p "$OUT_DIR"

PRIV_KEY="$OUT_DIR/donativoPrivada.der"
PUB_KEY="$OUT_DIR/donativoPublica.der"

if ! openssl genrsa 2048 2>/dev/null | openssl rsa -traditional -outform DER -out "$PRIV_KEY" 2>/dev/null; then
  openssl genrsa 2048 2>/dev/null | openssl rsa -outform DER -out "$PRIV_KEY" 2>/dev/null
fi

openssl rsa -inform DER -in "$PRIV_KEY" -RSAPublicKey_out -outform DER -out "$PUB_KEY" 2>/dev/null

# Legible por el usuario no-root ($APP_UID) cuando se monta :ro en Docker
chmod 644 "$PRIV_KEY" "$PUB_KEY"

openssl rsa -inform DER -in "$PRIV_KEY" -check -noout >/dev/null

echo "✅ Par de llaves RSA PKCS#1 DER generado y verificado en: $OUT_DIR"
ls -la "$PRIV_KEY" "$PUB_KEY"

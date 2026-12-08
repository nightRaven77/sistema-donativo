#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
if [ -f "$ROOT_DIR/.env" ]; then
  set -a
  # shellcheck disable=SC1091
  source "$ROOT_DIR/.env"
  set +a
fi

POSTGRES_USER="${POSTGRES_USER:-donativos}"
POSTGRES_DB="${POSTGRES_DB:-donativos_db}"
TIMESTAMP="$(date +%Y%m%d-%H%M%S)"
BACKUP_DIR="$ROOT_DIR/backups/$TIMESTAMP"

mkdir -p "$BACKUP_DIR"

echo "⏳ Respaldando PostgreSQL ($POSTGRES_DB)..."
docker exec donativos-db pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" --format=custom --compress=9 > "$BACKUP_DIR/donativos_db.dump"

UPLOADS_VOL="$(docker inspect -f '{{range .Mounts}}{{if eq .Destination "/app/uploads"}}{{.Name}}{{end}}{{end}}' donativos-web 2>/dev/null || true)"
if [ -n "$UPLOADS_VOL" ]; then
  echo "⏳ Respaldando volumen de archivos ($UPLOADS_VOL)..."
  docker run --rm \
    -v "${UPLOADS_VOL}:/data:ro" \
    -v "${BACKUP_DIR}:/backup" \
    alpine tar -czf /backup/web-uploads.tar.gz -C /data .
else
  echo "⚠️ No se detectó volumen Docker en /app/uploads (se omite web-uploads.tar.gz)."
fi

echo "✅ Respaldo completado en: $BACKUP_DIR"
ls -lh "$BACKUP_DIR"

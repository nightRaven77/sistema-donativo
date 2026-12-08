#!/usr/bin/env bash
set -euo pipefail

if [ $# -lt 2 ] || [ "$2" != "--confirm" ]; then
  echo "Uso: $0 <carpeta_respaldo> --confirm"
  echo "Ejemplo: $0 ./backups/20261208-154000 --confirm"
  exit 1
fi

ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
if [ -f "$ROOT_DIR/.env" ]; then
  set -a
  # shellcheck disable=SC1091
  source "$ROOT_DIR/.env"
  set +a
fi

POSTGRES_USER="${POSTGRES_USER:-donativos}"
POSTGRES_DB="${POSTGRES_DB:-donativos_db}"
BACKUP_DIR_ABS="$(cd "$1" && pwd)"

if [ ! -f "$BACKUP_DIR_ABS/donativos_db.dump" ]; then
  echo "❌ No se encontró $BACKUP_DIR_ABS/donativos_db.dump"
  exit 1
fi

echo "⏳ Restaurando PostgreSQL ($POSTGRES_DB) desde $BACKUP_DIR_ABS/donativos_db.dump..."
docker exec -i donativos-db pg_restore \
  -U "$POSTGRES_USER" \
  -d "$POSTGRES_DB" \
  --clean \
  --if-exists \
  --no-owner \
  --no-privileges < "$BACKUP_DIR_ABS/donativos_db.dump"

if [ -f "$BACKUP_DIR_ABS/web-uploads.tar.gz" ]; then
  UPLOADS_VOL="$(docker inspect -f '{{range .Mounts}}{{if eq .Destination "/app/uploads"}}{{.Name}}{{end}}{{end}}' donativos-web 2>/dev/null || true)"
  if [ -n "$UPLOADS_VOL" ]; then
    echo "⏳ Restaurando volumen de archivos ($UPLOADS_VOL)..."
    docker run --rm \
      -v "${UPLOADS_VOL}:/data" \
      -v "${BACKUP_DIR_ABS}:/backup:ro" \
      alpine sh -c "rm -rf /data/* && tar -xzf /backup/web-uploads.tar.gz -C /data"
  else
    echo "⚠️ No se detectó volumen Docker en /app/uploads; se omitió la restauración de archivos."
  fi
fi

echo "✅ Restauración completada."

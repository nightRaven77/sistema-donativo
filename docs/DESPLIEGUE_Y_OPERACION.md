# Guía de Despliegue y Operación

Checklist práctico para desplegar el sistema en un servidor o nuevo cliente, personalizar su marca blanca (White-Label), operar respaldos y resolver incidentes frecuentes.

---

## 1. Checklist de Alta para un Nuevo Cliente o Servidor

1. **Preparar variables de entorno**:
   ```bash
   cp .env.example .env
   ```
   Ajusta en `.env`:
   - `POSTGRES_PASSWORD`: contraseña robusta única (evita reutilizar contraseñas de ejemplo en producción).
   - `POSTGRES_DB`, `POSTGRES_USER`, `API_PORT`, `WEB_PORT` si necesitas puertos distintos.
2. **Generar llaves RSA JWT propias**:
   ```bash
   ./scripts/generate-jwt-keys.sh ./secrets/jwt
   ```
   Crea `donativoPrivada.der` y `donativoPublica.der` (2048 bits, formato PKCS#1 DER) con permisos `644` para el montaje `:ro` del contenedor no-root.
3. **Configurar correo saliente (opcional, si se envían correos de agradecimiento)**:
   Define las variables `Email__*` (`SmtpServer`, `SmtpPort`, `SenderEmail`, `SenderName`, `Username`, `Password`, `EnableSSL`) en `src/SistemaDonativos.Web/appsettings.Production.json` o como variables de entorno en `docker-compose.yml`.
4. **Personalizar identidad visual (White-Label)**:
   Por defecto aplica la identidad **NightRaven v1.0** (`Obsidian #111827`, `Azure #2563EB`, `Crimson #B91C1C`). Para adaptarla a otro cliente sin tocar código ni vistas Razor, sobrescribe `Branding__*`:
   - Coloca los logotipos del cliente bajo `src/SistemaDonativos.Web/wwwroot/assets/brand/<cliente>/`.
   - Para correos electrónicos (`EmailService`), proporciona `Branding__EmailLogoPath` en formato **PNG** (clientes como Gmail u Outlook bloquean SVG embebidos).
   - Ajusta `Branding__OrganizationName`, `Branding__ShortName`, `Branding__Subtitle`, `Branding__BaseColor`, `Branding__PrimaryColor`, `Branding__AccentDangerColor`, `Branding__SurfaceColor`, `Branding__ShowPoweredBy` y `Branding__PoweredByText`.
5. **Levantar servicios**:
   ```bash
   docker compose up -d --build
   ```

---

## 2. Despliegue detrás de Proxy Inverso TLS

Tanto `api` como `web` ejecutan `UseForwardedHeaders()` (`X-Forwarded-For` y `X-Forwarded-Proto`) al inicio de su pipeline. Cuando termines HTTPS en un proxy inverso delante de Docker:

- Mantén `WEB_ENABLE_HTTPS_REDIRECTION=false` y `JWT_REQUIRE_HTTPS_METADATA=false` en `.env` (el tráfico interno entre proxy y contenedores va por HTTP).
- Reenvía las cabeceras estándar de proxy desde tu servidor web.

### Ejemplo con Caddy
```caddyfile
donativos.tu-dominio.org {
    reverse_proxy 127.0.0.1:8080
}
```

### Ejemplo con Nginx
```nginx
server {
    listen 443 ssl http2;
    server_name donativos.tu-dominio.org;

    location / {
        proxy_pass http://127.0.0.1:8080;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
    }
}
```

---

## 3. Operación Diaria: Respaldos, Pruebas y Monitoreo

### Respaldos y Restauración
- **Respaldar PostgreSQL + archivos adjuntos** (`./backups/<timestamp>/donativos_db.dump` y `web-uploads.tar.gz`):
  ```bash
  ./scripts/backup.sh
  ```
- **Restaurar desde un respaldo** (requiere `--confirm`):
  ```bash
  ./scripts/restore.sh ./backups/<timestamp> --confirm
  ```

### Diagnóstico y Logs
- **Estado de salud real (API + PostgreSQL)**:
  ```bash
  curl -i http://localhost:5001/health
  ```
- **Logs en tiempo real**:
  ```bash
  docker logs -f donativos-api
  docker logs -f donativos-web
  ```
- **Archivos rotativos de Serilog** (volumen `api-logs` en `/app/logs/api-YYYYMMDD.txt`):
  ```bash
  docker exec donativos-api ls -lh /app/logs
  ```

### Pruebas Automatizadas
- **Ejecución local en Docker SDK**:
  ```bash
  docker run --rm -v "$(pwd)":/src:ro mcr.microsoft.com/dotnet/sdk:10.0-preview \
    bash -c "cp -r /src /work && cd /work && dotnet test tests/SistemaDonativos.Tests/SistemaDonativos.Tests.csproj -c Release --verbosity normal"
  ```
- **Integración continua**: Cada `push` o `pull_request` sobre `main` dispara `.github/workflows/ci.yml` (suite xUnit + build de imágenes `api` y `web`).

---

## 4. Solución de Problemas Frecuentes

| Síntoma | Causa probable | Solución |
| :--- | :--- | :--- |
| Error `UnauthorizedAccessException` leyendo assets o `/app/jwt-keys/*.der` en Docker | Permisos restrictivos del host (`700`/`600`) al copiar archivos desde OneDrive o generar llaves | Aplicar `chmod 644` a los archivos estáticos/llaves o regenerar con `./scripts/generate-jwt-keys.sh`. |
| Error de arranque `Clave privada/pública RSA no encontrada` | Falta la carpeta `secrets/jwt` con `donativoPrivada.der` y `donativoPublica.der` | Ejecutar `./scripts/generate-jwt-keys.sh ./secrets/jwt` y reiniciar `api`. |
| Puerto `5000` ocupado en macOS | Receptor AirPlay reserva el puerto `5000` | El proyecto mapea `API_PORT=5001` por defecto en `.env`. |
| Cambios visuales CSS no reflejados tras reconstruir `web` | Caché agresiva de hojas de estilo en el navegador | Realizar recarga forzada (`Cmd + Shift + R` en macOS / `Ctrl + Shift + R` en Windows/Linux). |

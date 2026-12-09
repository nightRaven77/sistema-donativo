# Arquitectura del Sistema

Sistema integral de gestión de donativos construido como monorepo **.NET 10** sobre **PostgreSQL 16**, desacoplado en tres capas ejecutables en contenedores Docker y acompañado por un proyecto de pruebas unitarias.

---

## 1. Topología de Servicios

```mermaid
flowchart LR
    U["Navegador / Cliente"] -->|"HTTP / HTTPS"| RP["Proxy Inverso TLS (Opcional: Nginx / Caddy / Traefik)"]
    RP -->|"X-Forwarded-For, X-Forwarded-Proto :8080"| WEB["donativos-web (ASP.NET Core MVC .NET 10)"]
    WEB -->|"REST JSON + Bearer JWT :8080"| API["donativos-api (REST API .NET 10)"]
    API -->|"Npgsql / EF Core :5432"| DB[("donativos-db (PostgreSQL 16 Alpine)")]

    WEB --- V1[("web-uploads (/app/uploads)")]
    WEB --- V2[("web-keys (/app/keys)")]
    API --- V3[("api-logs (/app/logs)")]
    API -.->|":ro (/app/jwt-keys)"| V4["secrets/jwt (*.der)"]
    DB --- V5[("postgres-data (/var/lib/postgresql/data)")]
```

### Contenedores en `docker-compose.yml`

| Servicio | Contenedor | Puerto Host | Puerto Interno | Almacenamiento / Montajes |
| :--- | :--- | :---: | :---: | :--- |
| `postgres` | `donativos-db` | `${POSTGRES_PORT:-5432}` | `5432` | Volumen `postgres-data` + `database/init.sql` (`:ro`) |
| `api` | `donativos-api` | `${API_PORT:-5001}` | `8080` | Volumen `api-logs` + `${JWT_KEYS_DIR:-./secrets/jwt}` (`:ro`) |
| `web` | `donativos-web` | `${WEB_PORT:-8080}` | `8080` | Volúmenes `web-uploads` y `web-keys` |

---

## 2. Estructura del Monorepo

```text
sistema-donativos/
├── SistemaDonativos.sln                # Solución unificada (.NET 10)
├── docker-compose.yml                  # Orquestación PostgreSQL + API + Web
├── .env.example                        # Plantilla de variables de entorno
├── database/
│   └── init.sql                        # Esquema PostgreSQL (20 tablas) y datos semilla
├── docs/                               # Documentación técnica y operativa
├── scripts/
│   ├── generate-jwt-keys.sh            # Generación/rotación de llaves RSA PKCS#1 DER
│   ├── backup.sh                       # Respaldo de PostgreSQL + web-uploads
│   └── restore.sh                      # Restauración guiada (--confirm)
├── src/
│   ├── SistemaDonativos.Shared/        # Contratos y DTOs compartidos
│   ├── SistemaDonativos.Api/           # Backend REST API, EF Core + Npgsql, Swagger, Serilog
│   └── SistemaDonativos.Web/           # Portal MVC Razor, White-Label, MailKit, EPPlus
└── tests/
    └── SistemaDonativos.Tests/         # Pruebas unitarias xUnit
```

---

## 3. Modelo de Datos (`database/init.sql`)

La base `donativos_db` se inicializa automáticamente en el primer arranque mediante `database/init.sql` con **20 tablas** agrupadas por dominio:

| Dominio | Tablas | Propósito |
| :--- | :--- | :--- |
| **Seguridad y Catálogos** | `almacenes`, `categorias`, `usuarios`, `usuarios_admin`, `articulos`, `donadores`, `contactos_donadores`, `beneficiarios` | Centros de acopio/almacenes, usuarios con hash de contraseña, catálogo de artículos, donadores y beneficiarios. |
| **Entradas (Donativos)** | `donativos`, `donativos_detalle`, `donativos_archivos` | Recepción de donativos en especie o efectivo, líneas de detalle y archivos adjuntos de evidencia. |
| **Inventario y Kardex** | `inventario`, `movimientos_inventario` | Existencias por almacén/artículo y trazabilidad histórica (kardex) de entradas, salidas y traspasos. |
| **Egresos (Salidas)** | `salidas`, `salidas_detalle`, `salidas_archivos` | Entregas a beneficiarios, mermas o bajas, sus partidas y documentos de soporte. |
| **Logística (Traspasos)** | `traspasos`, `traspasos_detalle`, `traspasos_archivos` | Envíos y recepciones entre almacenes con control de estatus y evidencia adjunta. |
| **Auditoría** | `bitacoras` | Registro de operaciones realizadas en el sistema. |

---

## 4. Seguridad, Autenticación y Sesiones

1. **Autenticación Web (`SistemaDonativos.Web`)**:
   - Autenticación por cookie (`CookieAuthenticationDefaults`, expiración deslizante de 180 min) + sesión en memoria del servidor (`AddSession`).
   - Las llaves de **DataProtection** se persisten en `/app/keys` (volumen `web-keys` configurado con `DataProtection__KeysPath`) para no invalidar cookies activas al reiniciar o actualizar el contenedor web.
2. **Autenticación API (`SistemaDonativos.Api`)**:
   - Emisión y validación de **JWT RS256** (`Issuer: "Sistema-Donativos"`, `Audience: "Centro-acopio"`, vigencia de 10 horas) mediante par asimétrico RSA de 2048 bits en formato **PKCS#1 DER**.
   - Las llaves residen fuera de Git (`secrets/jwt/`), se montan como solo lectura en `/app/jwt-keys` y pueden rotarse con `./scripts/generate-jwt-keys.sh`.
3. **Compatibilidad Criptográfica de Contraseñas**:
   - `PasswordHashHelper` replica en .NET (`Encoding.Unicode` + `SHA256.HashData` + `CryptographicOperations.FixedTimeEquals`) el esquema heredado de `HASHBYTES('SHA2_256', ...)`, permitiendo conservar usuarios y contraseñas migradas a PostgreSQL.
4. **Proxy Inverso TLS**:
   - Tanto la API como el portal Web habilitan `UseForwardedHeaders()` para respetar `X-Forwarded-For` y `X-Forwarded-Proto` cuando operan detrás de Nginx, Caddy o Traefik.

---

## 5. Observabilidad y White-Label

- **Trazabilidad HTTP**: `CorrelationIdMiddleware` propaga la cabecera `X-Correlation-Id` en cada petición y `GlobalExceptionHandlerMiddleware` estandariza errores no controlados como `{ message, reference_id, status }`.
- **Logging estructurado**: Serilog escribe en consola y en archivos rotativos diarios (`/app/logs/api-.txt` en el volumen `api-logs`).
- **Diagnóstico en vivo (`/health`)**: `PostgresHealthCheck` ejecuta `SELECT 1` sobre PostgreSQL e informa el estado consolidado (`self` + `postgresql`) en JSON.
- **Identidad White-Label**: `BrandingOptions` + `_BrandTheme.cshtml` + [nightraven.css](../src/SistemaDonativos.Web/wwwroot/assets/brand/nightraven/nightraven.css) centralizan tipografía (`Inter` / `JetBrains Mono`), colores (`Obsidian #111827`, `Azure #2563EB`, `Crimson #B91C1C`), logotipos y correos en [EmailService.cs](../src/SistemaDonativos.Web/Services/EmailService.cs) mediante configuración `Branding__*`.

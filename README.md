# Sistema de Donativos (Monorepo)

Sistema integral de gestión de donaciones, control de existencias en almacenes, salidas a beneficiarios y traspasos logísticos entre centros de acopio en tiempo real.

---

## 📚 Documentación

| Guía | Contenido |
| :--- | :--- |
| [Arquitectura del Sistema](docs/ARQUITECTURA.md) | Topología Docker, estructura del monorepo, esquema PostgreSQL (20 tablas), seguridad JWT/DataProtection y observabilidad. |
| [Referencia de API REST](docs/API.md) | Endpoints por módulo (Auth, Donativos, Salidas, Traspasos, Consultas, Reportes y Catálogos), autenticación Bearer y formato de errores. |
| [Despliegue y Operación](docs/DESPLIEGUE_Y_OPERACION.md) | Alta de nuevos clientes, configuración White-Label, proxy inverso (Caddy/Nginx), respaldos y solución de fallos frecuentes. |

---

## 🏛️ Arquitectura del Proyecto

El proyecto está organizado como un **Monorepo** moderno en **.NET 10** bajo una única solución (`SistemaDonativos.sln`), permitiendo compartir contratos, optimizar la compilación y gestionar los despliegues de forma unificada.

```
sistema-donativos/
├── SistemaDonativos.sln         # Solución principal que agrupa todos los proyectos
├── docker-compose.yml           # Orquestación de servicios (PostgreSQL + API + Web)
├── .env.example                 # Plantilla de variables de entorno
├── .github/workflows/ci.yml     # Pipeline CI (pruebas xUnit + build Docker)
├── database/
│   └── init.sql                 # Esquema PostgreSQL (20 tablas) y datos semilla iniciales
├── docs/                        # Documentación técnica y de operación
├── scripts/                     # Utilidades de llaves JWT, respaldo y restauración
├── src/
│   ├── SistemaDonativos.Shared/ # Biblioteca de clases común (.NET 10)
│   │   ├── Models/              # DTOs y contratos compartidos (ej. AuthDtos.cs)
│   │   └── SistemaDonativos.Shared.csproj
│   │
│   ├── SistemaDonativos.Api/    # Backend REST API (.NET 10)
│   │   ├── Controllers/         # Endpoints REST (Auth, Donativos, Inventario, Reportes, etc.)
│   │   ├── HealthChecks/        # Verificación real contra PostgreSQL (/health)
│   │   ├── Middleware/          # Manejador global de excepciones y correlación
│   │   ├── Services/            # Lógica de negocio y consultas Npgsql / EF Core
│   │   ├── Dockerfile           # Construcción multi-stage optimizada
│   │   └── SistemaDonativos.Api.csproj
│   │
│   └── SistemaDonativos.Web/    # Frontend MVC (.NET 10)
│       ├── Controllers/         # Controladores de presentación (Acceso, Registros, etc.)
│       ├── Models/              # ViewModels y configuración White-Label (BrandingOptions)
│       ├── Views/               # Vistas Razor responsivas y temas de marca
│       ├── wwwroot/             # Assets estáticos (CSS, JS, activos NightRaven)
│       ├── Dockerfile           # Construcción multi-stage
│       └── SistemaDonativos.Web.csproj
└── tests/
    └── SistemaDonativos.Tests/  # Pruebas unitarias xUnit
```

---

## 🚀 Despliegue Rápido con Docker Compose

La forma recomendada de ejecutar el ecosistema completo (Frontend, API y PostgreSQL) es usando **Docker Compose**. En el primer arranque, el motor de base de datos **se inicializa automáticamente** ejecutando `database/init.sql`.

### 1. Preparar variables de entorno y llaves JWT (primera vez):
```bash
cp .env.example .env
./scripts/generate-jwt-keys.sh ./secrets/jwt
```

Edita `.env` para definir una contraseña segura en `POSTGRES_PASSWORD` (en producción nunca reutilices contraseñas de ejemplo).

### 2. Iniciar todos los servicios:
```bash
docker compose up -d
```

*(Si modificaste código o paquetes, reconstruye las imágenes con `docker compose up -d --build`.)*

### 3. Servicios disponibles:

| Componente | Servicio | URL / Puerto | Descripción |
| :--- | :--- | :--- | :--- |
| **Frontend Web** | `web` | [http://localhost:8080](http://localhost:8080) | Interfaz visual del sistema |
| **API REST** | `api` | [http://localhost:5001](http://localhost:5001) | Backend y servicios REST |
| **Health Check** | `api` | [http://localhost:5001/health](http://localhost:5001/health) | Diagnóstico de salud en vivo |
| **PostgreSQL 16** | `postgres` | `localhost:5432` | Motor de base de datos nativo |

> [!NOTE]  
> El puerto de la API en el host está mapeado a `5001:8080` para evitar colisiones con el receptor AirPlay de macOS que reserva el puerto 5000.

---

## 🗄️ Base de Datos (PostgreSQL 16)

El entorno utiliza **`postgres:16-alpine`**, nativo tanto en procesadores Intel/AMD como en **Apple Silicon (M1/M2/M3/M4)**, con inicialización automática al crear el volumen por primera vez mediante `database/init.sql`.

### Parámetros de conexión (DBeaver, pgAdmin, DataGrip, TablePlus):
- **Host / Servidor**: `localhost`
- **Puerto**: `5432`
- **Base de Datos**: `donativos_db`
- **Usuario**: `donativos` (o el valor de `POSTGRES_USER` en `.env`)
- **Contraseña**: configurada en `POSTGRES_PASSWORD` dentro de `.env`

### Acceso rápido por terminal (`psql`):
```bash
# Abrir sesión interactiva
docker exec -it donativos-db psql -U donativos -d donativos_db

# Listar todas las tablas creadas
docker exec -i donativos-db psql -U donativos -d donativos_db -c "\dt"
```

### Reiniciar la base de datos desde cero (opcional):
Si deseas borrar todos los datos y volver a ejecutar `database/init.sql` limpiamente:
```bash
docker compose down -v
docker compose up -d
```

---

## 💻 Desarrollo Local (CLI de .NET)

Si deseas ejecutar o depurar los proyectos directamente en tu máquina anfitriona sin contenedores:

### Requisitos previos:
- [.NET 10.0 SDK](https://dotnet.microsoft.com/)
- Instancia de PostgreSQL 16 activa con la base `donativos_db` inicializada mediante `database/init.sql`

### 1. Restaurar dependencias y compilar:
```bash
dotnet restore SistemaDonativos.sln
dotnet build SistemaDonativos.sln
```

### 2. Ejecutar la API:
```bash
dotnet run --project src/SistemaDonativos.Api
```

### 3. Ejecutar el Portal Web:
```bash
dotnet run --project src/SistemaDonativos.Web
```

---

## ⚙️ Variables de Entorno y Configuración

| Variable | Descripción | Valor por Defecto en Docker |
| :--- | :--- | :--- |
| `ConnectionStrings__donativosCn` | Cadena de conexión a PostgreSQL | Construida con variables de `.env` (`Host=postgres;...`) |
| `Jwt__Asymmetric__PublicKey` | Ruta de la llave pública RSA (PKCS#1 DER) | `/app/jwt-keys/donativoPublica.der` (montaje `:ro`) |
| `Jwt__Asymmetric__PrivateKey` | Ruta de la llave privada RSA (PKCS#1 DER) | `/app/jwt-keys/donativoPrivada.der` (montaje `:ro`) |
| `Jwt__RequireHttpsMetadata` | Exigir HTTPS para metadatos de autenticación JWT | `false` |
| `AppSettings__EnableHttpsRedirection` | Activar redirección HTTP -> HTTPS directa en Web | `false` (recomendado detrás de proxy TLS) |
| `apiUrl` | URL de la API consumida por la Web | `http://api:8080/` |
| `ASPNETCORE_ENVIRONMENT` | Entorno de ASP.NET Core | `Production` (Docker) / `Development` (Local) |
| `FileStorage__NasPath` | Ruta para almacenamiento persistente de archivos/comprobantes | `/app/uploads` (volumen `web-uploads`) |
| `DataProtection__KeysPath` | Carpeta persistente para llaves de sesión/cookies Web | `/app/keys` (volumen `web-keys`) |
| `logPath__path` | Ruta para logs estructurados | `/app/logs/api-.txt` |

### 🔒 Seguridad y Despliegue detrás de Proxy Inverso (Nginx / Caddy / Traefik)
- **Secretos fuera de Git**: `.env`, `secrets/` y `*.der` están excluidos en `.gitignore` y `.dockerignore`.
- **Rotación de llaves JWT**: Ejecuta `./scripts/generate-jwt-keys.sh ./secrets/jwt` antes de desplegar en un nuevo entorno o cliente y reinicia el servicio `api`.
- **Proxy Inverso TLS**: Tanto `api` como `web` procesan `X-Forwarded-For` y `X-Forwarded-Proto` mediante `UseForwardedHeaders()`. Al usar Nginx/Caddy/Traefik con HTTPS terminado en el proxy, mantén `WEB_ENABLE_HTTPS_REDIRECTION=false` y reenvía `X-Forwarded-Proto: https`.

---

## 🧪 Pruebas Automatizadas y CI

El repositorio incluye pruebas unitarias con xUnit en `tests/SistemaDonativos.Tests` y validación automática en GitHub Actions ([.github/workflows/ci.yml](.github/workflows/ci.yml)).

Para ejecutarlas localmente sin instalar el SDK de .NET en el host:
```bash
docker run --rm -v "$(pwd)":/src:ro mcr.microsoft.com/dotnet/sdk:10.0-preview \
  bash -c "cp -r /src /work && cd /work && dotnet test tests/SistemaDonativos.Tests/SistemaDonativos.Tests.csproj -c Release --verbosity normal"
```

---

## 💾 Respaldos y Restauración

Para respaldar PostgreSQL (`donativos_db.dump`) y los comprobantes del volumen `web-uploads` (`web-uploads.tar.gz`) bajo `./backups/<timestamp>/`:
```bash
./scripts/backup.sh
```

Para restaurar desde una carpeta de respaldo (requiere confirmación explícita):
```bash
./scripts/restore.sh ./backups/<timestamp> --confirm
```

---

## ✨ Mejoras de Arquitectura y Rendimiento Implementadas

1. **Migración a PostgreSQL 16 Nativo**:
   - Reemplazo completo de SQL Server emulado (`~1.5 GB`) por PostgreSQL 16 Alpine nativo (`~90 MB`), reduciendo drásticamente el consumo de memoria RAM y eliminando pasos manuales de restauración en el primer arranque.
   - Esquema relacional e inicialización declarativa mediante `database/init.sql`, manteniendo compatibilidad criptográfica con los hashes de contraseña de usuarios existentes.
2. **Monorepo Unificado**:
   - Integración de proyectos en una arquitectura limpia y desacoplada mediante `src/SistemaDonativos.Shared`.
3. **Acceso Asíncrono no Bloqueante**:
   - Consultas y reportes ejecutados de forma asíncrona con `Npgsql` (`OpenAsync()`, `ExecuteReaderAsync()`) y EF Core.
4. **Observabilidad y Manejo Global de Errores**:
   - `GlobalExceptionHandlerMiddleware`: Captura centralizada de excepciones con respuestas consistentes `{ message, reference_id, status }`.
   - Trazabilidad con cabecera `X-Correlation-Id` en cada petición y endpoint `/health`.
5. **Renovación Visual y Accesibilidad**:
   - Interfaz moderna y responsiva en el portal MVC con soporte de almacenamiento persistente de archivos mediante volúmenes Docker (`web-uploads`).
   - Sistema de identidad configurable **White-Label** basado en los tokens normativos de **NightRaven** (`Inter`, `JetBrains Mono`, `Obsidian #111827`, `Azure #2563EB`, `Crimson #B91C1C`).

---

## 🎨 Personalización de Marca (White-Label)

El portal web utiliza por defecto los tokens normativos y activos oficiales de **NightRaven** ubicados en `src/SistemaDonativos.Web/wwwroot/assets/brand/nightraven/`.

Para adaptar el sistema a un cliente u organización distinta sin modificar el código ni las vistas, sobrescribe la sección `Branding` en `appsettings.Production.json` o mediante variables de entorno en `docker-compose.yml`:

| Variable (`Branding__*`) | Descripción | Valor por Defecto |
| :--- | :--- | :--- |
| `Branding__OrganizationName` | Nombre completo mostrado en Login y comprobantes | `Sistema Integral de Donativos` |
| `Branding__ShortName` | Título corto en pestaña, topbar y sidebar | `Sistema de Donativos` |
| `Branding__Subtitle` | Subtítulo operativo bajo la marca | `Control de Inventario y Acopio` |
| `Branding__LogoDarkPath` | Ruta del logotipo para fondo oscuro (Login) | `/assets/brand/nightraven/logo-normative.svg` |
| `Branding__MarkPath` | Ruta del isotipo/mark para sidebar, móvil e impresiones | `/assets/brand/nightraven/nightraven-mark-on-light.svg` |
| `Branding__EmailLogoPath` | Ruta PNG del logotipo/isotipo para correos electrónicos | `/assets/brand/nightraven/nightraven-mark-on-light.png` |
| `Branding__FaviconPath` | Ruta del favicon SVG | `/assets/brand/nightraven/nightraven-mark-on-light.svg` |
| `Branding__PrimaryColor` | Color primario de acción y énfasis | `#2563EB` |
| `Branding__BaseColor` | Color base de barras y texto principal | `#111827` |
| `Branding__AccentDangerColor` | Color de alertas y errores | `#B91C1C` |
| `Branding__SurfaceColor` | Color de superficie base en fondo y tablas | `#F8FAFC` |
| `Branding__ShowPoweredBy` | Mostrar firma tecnológica de pie (`true` / `false`) | `true` |
| `Branding__PoweredByText` | Texto de autoría / plataforma | `Erick David Mejía Pérez · NightRaven` |

# Referencia de Endpoints — API REST

Documentación de las rutas expuestas por `SistemaDonativos.Api`.

## Convenciones Generales

- **URL Base local (Docker)**: `http://localhost:5001`
- **Serialización JSON**: `camelCase` para propiedades y diccionarios.
- **Autenticación**: Esquema `Bearer <JWT>` (RS256). Todos los controladores requieren `[Authorize]` excepto `GET /health`, `POST /Auth/login` y `POST /Usuario/registrar`.
- **Trazabilidad y errores**: Cada respuesta incluye `X-Correlation-Id`. Ante excepciones no controladas, `GlobalExceptionHandlerMiddleware` devuelve:
  ```json
  {
    "message": "Descripción del error o mensaje genérico en producción",
    "reference_id": "uuid-correlacion",
    "status": 500
  }
  ```
- **Swagger / OpenAPI**: Disponible en `/swagger` cuando `ASPNETCORE_ENVIRONMENT=Development`.

---

## 1. Salud y Autenticación

| Método | Ruta | Auth | Descripción |
| :--- | :--- | :---: | :--- |
| `GET` | `/health` | No | Estado consolidado de la API (`self`) y conectividad real contra PostgreSQL (`postgresql`). |
| `POST` | `/Auth/login` | No | Valida `username` / `password` contra PostgreSQL y devuelve token JWT RS256 más datos del centro/bodega. |
| `POST` | `/Usuario/registrar` | No | Registro de nuevo usuario en el sistema. |

---

## 2. Donativos (Entradas)

Controlador: `DonativoController` (`[Route("[controller]")]`, `[Authorize]`).

| Método | Ruta | Descripción |
| :--- | :--- | :--- |
| `POST` | `/Donativo` | Registra un nuevo donativo (y sus detalles/archivos) actualizando inventario y movimientos. |
| `GET` | `/Donativo` | Lista donativos registrados. |
| `GET` | `/Donativo/miUsuario` | Lista donativos filtrados por el usuario autenticado. |
| `GET` | `/Donativo/{id}` | Obtiene la cabecera de un donativo por ID (`int`). |
| `GET` | `/Donativo/{id}/detalles` | Obtiene las partidas detalladas del donativo (`int`). |
| `PUT` | `/Donativo/{id}` | Actualiza un donativo existente. |
| `POST` | `/Donativo/{id}/cancelar` | Cancela un donativo y revierte su impacto según reglas de negocio. |
| `DELETE` | `/Donativo/{id}` | Elimina/desactiva un registro de donativo (`int`). |

---

## 3. Salidas (Egresos)

Controlador: `SalidaController` (`[Route("[controller]")]`, `[Authorize]`).  
Tipos permitidos por `TipoSalidaAttribute`: `donacion`, `merma`, `baja`.

| Método | Ruta | Descripción |
| :--- | :--- | :--- |
| `POST` | `/Salida` | Registra una salida con descuento automático de inventario. |
| `GET` | `/Salida` | Lista las salidas registradas. |
| `GET` | `/Salida/miUsuario` | Lista las salidas asociadas al usuario autenticado. |
| `GET` | `/Salida/{id}` | Obtiene el encabezado de una salida por ID (`int`). |
| `GET` | `/Salida/{id}/detalles` | Obtiene el detalle de artículos de una salida (`int`). |
| `PUT` | `/Salida/{id}` | Actualiza una salida existente (`int`). |
| `DELETE` | `/Salida/{id}` | Elimina/cancela una salida (`int`). |

---

## 4. Traspasos (Logística entre Almacenes)

Controlador: `TraspasoController` (`[Route("[controller]")]`, `[Authorize]`).

| Método | Ruta | Descripción |
| :--- | :--- | :--- |
| `POST` | `/Traspaso` | Crea una orden de traspaso entre almacenes/centros de acopio. |
| `GET` | `/Traspaso` | Lista los traspasos registrados. |
| `GET` | `/Traspaso/miUsuario` | Lista los traspasos del usuario autenticado. |
| `GET` | `/Traspaso/{id}` | Obtiene el detalle de un traspaso específico (`int`). |
| `POST` | `/Traspaso/{id}/recibir` | Confirma la recepción del traspaso en el almacén destino (`int`). |
| `POST` | `/Traspaso/{id}/cancelar` | Cancela un traspaso (`int`). |
| `DELETE` | `/Traspaso/{id}` | Elimina un traspaso (`int`). |

---

## 5. Consultas e Inventario

Controlador: `ConsultaController` (`[Route("[controller]")]`, `[Authorize]`).

| Método | Ruta | Descripción |
| :--- | :--- | :--- |
| `GET` | `/Consulta/movimientos` | Consulta movimientos históricos de inventario con filtros. |
| `GET` | `/Consulta/movimientos/{tipo}/{id}` | Obtiene el detalle de un movimiento específico por tipo e identificador. |
| `GET` | `/Consulta/inventario/almacen/{idAlmacen}` | Consulta existencias actuales por almacén. |
| `GET` | `/Consulta/inventario/estadisticas/{idAlmacen}` | Indicadores resumidos de inventario y stock para el almacén indicado. |

---

## 6. Reportes

Controlador: `ReportesController` (`[Route("[controller]")]`, `[Authorize]`).

| Método | Ruta | Descripción |
| :--- | :--- | :--- |
| `POST` | `/Reportes/entradas` | Genera datos/exportación de reporte de entradas por rango/filtros. |
| `POST` | `/Reportes/salidas` | Genera datos/exportación de reporte de salidas. |
| `POST` | `/Reportes/traspasos` | Genera datos/exportación de reporte de traspasos. |
| `POST` | `/Reportes/existencias` | Genera reporte consolidado de existencias actuales. |
| `POST` | `/Reportes/kardex` | Genera reporte de movimientos (kardex) de inventario. |
| `GET` | `/Reportes/{id}/ssrs` | Endpoint heredado de impresión SSRS (`?tipoReporte=1\|2\|3`). *Nota: las impresiones activas de comprobantes se generan en Razor desde `SistemaDonativos.Web` (`Registros/Impresion`).* |

---

## 7. Catálogos

Prefijo común: `/catalogos/[controller]`, todos con `[Authorize]`.

| Recurso | Rutas disponibles |
| :--- | :--- |
| **Almacenes** | `GET /catalogos/Almacen` |
| **Artículos** | `GET /catalogos/Articulo`, `GET /catalogos/Articulo/{id:int}`, `GET /catalogos/Articulo/buscar/{nombre}`, `GET /catalogos/Articulo/categoria`, `GET /catalogos/Articulo/stock/{idAlmacen:int}`, `POST /catalogos/Articulo`, `PUT /catalogos/Articulo`, `DELETE /catalogos/Articulo/{id:int}` |
| **Beneficiarios** | `GET /catalogos/Beneficiario`, `GET /catalogos/Beneficiario/{id:int}`, `GET /catalogos/Beneficiario/buscar/{nombre}`, `POST /catalogos/Beneficiario`, `PUT /catalogos/Beneficiario/{id:int}`, `DELETE /catalogos/Beneficiario/{id:int}` |
| **Donadores** | `GET /catalogos/Donador`, `GET /catalogos/Donador/{id:int}`, `GET /catalogos/Donador/buscar/{nombre}`, `POST /catalogos/Donador`, `PUT /catalogos/Donador/{id:int}`, `DELETE /catalogos/Donador/{id:int}` |
| **Contactos de Donador** | `GET /catalogos/contactoDonador`, `GET /catalogos/contactoDonador/{id:int}`, `GET /catalogos/contactoDonador/donador/{id:int}`, `POST /catalogos/contactoDonador`, `PUT /catalogos/contactoDonador`, `DELETE /catalogos/contactoDonador/{id:int}` |

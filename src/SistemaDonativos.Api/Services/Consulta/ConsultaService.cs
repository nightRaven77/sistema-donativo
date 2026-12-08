using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using apiDonativos.Models.Dtos.Consulta;
using apiDonativos.Services.Base;

namespace apiDonativos.Services.Consulta
{
    /// <summary>
    /// Servicio para consultas complejas de movimientos e inventario sobre PostgreSQL (Npgsql).
    /// Mantiene exactamente el mismo contrato DataSet / DTOs que el esquema original.
    /// </summary>
    public class ConsultaService : InventarioServiceBase<ConsultaService>, IConsultaService
    {
        private readonly string _connectionString;

        public ConsultaService(
            ApplicationDbContext context,
            IConfiguration configuration,
            ILogger<ConsultaService> logger)
            : base(context, configuration, logger)
        {
            _connectionString = configuration.GetConnectionString("donativosCn")
                ?? throw new InvalidOperationException("Connection string 'donativosCn' no configurada");
        }

        #region Consulta Movimientos

        /// <summary>
        /// Consulta unificada de movimientos con filtros dinámicos y paginación.
        /// Equivalente PostgreSQL de sp_Consulta_Movimientos.
        /// </summary>
        public async Task<ConsultaMovimientosResponse> ConsultarMovimientosAsync(ConsultaMovimientosRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request), "Los parámetros de consulta son requeridos");

            _logger.LogInformation(
                "Ejecutando consulta de movimientos. Tipo: {TipoMovimiento}, Fechas: {FechaInicio} - {FechaFin}",
                request.tipo_movimiento,
                request.fecha_inicio,
                request.fecha_fin
            );

            try
            {
                var dataSet = new DataSet();
                int pagina = Math.Max(request.pagina, 1);
                int registrosPorPagina = Math.Clamp(request.registros_por_pagina, 1, 100);
                int offset = (pagina - 1) * registrosPorPagina;
                string tipoMov = string.IsNullOrWhiteSpace(request.tipo_movimiento) ? "todos" : request.tipo_movimiento.ToLowerInvariant();

                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();
                    using (var transaction = await connection.BeginTransactionAsync())
                    {
                        const string createTempSql = @"
                            CREATE TEMP TABLE tmp_todos_movimientos (
                                id INT,
                                tipo TEXT,
                                folio TEXT,
                                fecha TIMESTAMP WITHOUT TIME ZONE,
                                descripcion TEXT,
                                responsable TEXT,
                                tipo_responsable TEXT,
                                almacen_origen TEXT,
                                almacen_destino TEXT,
                                total_articulos INT,
                                cantidad_total NUMERIC(18, 2),
                                estatus TEXT,
                                observaciones TEXT,
                                fecha_orden TIMESTAMP WITHOUT TIME ZONE
                            ) ON COMMIT DROP;";

                        using (var createCmd = new NpgsqlCommand(createTempSql, connection, transaction))
                        {
                            await createCmd.ExecuteNonQueryAsync();
                        }

                        const string insertSql = @"
                            WITH Entradas AS (
                                SELECT
                                    d.id_donativo AS id,
                                    'entrada'::text AS tipo,
                                    d.folio::text,
                                    d.fecha_recepcion AS fecha,
                                    CONCAT('Donación de ', don.nombre, ' - ', COUNT(DISTINCT dd.id_articulo), ' artículo(s)') AS descripcion,
                                    don.nombre::text AS responsable,
                                    'donador'::text AS tipo_responsable,
                                    alm.nombre::text AS almacen_origen,
                                    NULL::text AS almacen_destino,
                                    COUNT(DISTINCT dd.id_articulo)::int AS total_articulos,
                                    COALESCE(SUM(dd.cantidad_recibida), 0)::numeric(18, 2) AS cantidad_total,
                                    d.estatus::text,
                                    d.observaciones::text,
                                    d.fecha_recepcion AS fecha_orden
                                FROM donativos d
                                INNER JOIN donadores don ON d.id_donador = don.id_donador
                                INNER JOIN almacenes alm ON d.id_almacen = alm.id_almacen
                                LEFT JOIN donativos_detalle dd ON d.id_donativo = dd.id_donativo
                                WHERE (@tipo_movimiento = 'todos' OR @tipo_movimiento = 'entrada')
                                  AND (@fecha_inicio IS NULL OR d.fecha_recepcion >= @fecha_inicio)
                                  AND (@fecha_fin IS NULL OR d.fecha_recepcion <= @fecha_fin)
                                  AND (@id_almacen IS NULL OR d.id_almacen = @id_almacen)
                                  AND (@id_donador IS NULL OR d.id_donador = @id_donador)
                                  AND (@id_articulo IS NULL OR dd.id_articulo = @id_articulo)
                                  AND (
                                      @estatus IS NULL
                                      OR LOWER(d.estatus) = LOWER(
                                          CASE LOWER(@estatus)
                                              WHEN 'completado' THEN 'Recibido'
                                              WHEN 'pendiente' THEN 'Recibido'
                                              WHEN 'cancelado' THEN 'cancelado'
                                              ELSE 'Recibido'
                                          END
                                      )
                                  )
                                  AND (@folio IS NULL OR d.folio ILIKE '%' || @folio || '%')
                                GROUP BY d.id_donativo, d.folio, d.fecha_recepcion, don.nombre, alm.nombre, d.estatus, d.observaciones
                            ),
                            SalidasCTE AS (
                                SELECT
                                    s.id_salida AS id,
                                    'salida'::text AS tipo,
                                    s.folio::text,
                                    s.fecha_salida AS fecha,
                                    CONCAT(
                                        CASE LOWER(COALESCE(s.tipo_salida, ''))
                                            WHEN 'donacion' THEN 'Donación a '
                                            WHEN 'merma' THEN 'Merma - '
                                            WHEN 'baja' THEN 'Baja - '
                                            ELSE 'Salida a '
                                        END,
                                        COALESCE(ben.nombre, s.recibio, ''),
                                        ' - ',
                                        COUNT(DISTINCT sd.id_articulo),
                                        ' artículo(s)'
                                    ) AS descripcion,
                                    COALESCE(ben.nombre, s.recibio, '')::text AS responsable,
                                    'beneficiario'::text AS tipo_responsable,
                                    alm.nombre::text AS almacen_origen,
                                    NULL::text AS almacen_destino,
                                    COUNT(DISTINCT sd.id_articulo)::int AS total_articulos,
                                    COALESCE(SUM(sd.cantidad_entregada), 0)::numeric(18, 2) AS cantidad_total,
                                    s.estatus::text,
                                    s.observaciones::text,
                                    s.fecha_salida AS fecha_orden
                                FROM salidas s
                                LEFT JOIN beneficiarios ben ON s.id_beneficiario = ben.id_beneficiario
                                INNER JOIN almacenes alm ON s.id_almacen_origen = alm.id_almacen
                                LEFT JOIN salidas_detalle sd ON s.id_salida = sd.id_salida
                                WHERE (@tipo_movimiento = 'todos' OR @tipo_movimiento = 'salida')
                                  AND (@fecha_inicio IS NULL OR s.fecha_salida >= @fecha_inicio)
                                  AND (@fecha_fin IS NULL OR s.fecha_salida <= @fecha_fin)
                                  AND (@id_almacen IS NULL OR s.id_almacen_origen = @id_almacen)
                                  AND (@id_beneficiario IS NULL OR s.id_beneficiario = @id_beneficiario)
                                  AND (@id_articulo IS NULL OR sd.id_articulo = @id_articulo)
                                  AND (
                                      @estatus IS NULL
                                      OR LOWER(s.estatus) = LOWER(
                                          CASE LOWER(@estatus)
                                              WHEN 'completado' THEN 'Entregada'
                                              WHEN 'pendiente' THEN 'Pendiente'
                                              WHEN 'cancelado' THEN 'cancelada'
                                              ELSE 'Entregada'
                                          END
                                      )
                                  )
                                  AND (@folio IS NULL OR s.folio ILIKE '%' || @folio || '%')
                                GROUP BY s.id_salida, s.folio, s.fecha_salida, ben.nombre, s.recibio, alm.nombre, s.tipo_salida, s.estatus, s.observaciones
                            ),
                            TraspasosCTE AS (
                                SELECT
                                    t.id_traspaso AS id,
                                    'traspaso'::text AS tipo,
                                    t.folio::text,
                                    t.fecha_traspaso AS fecha,
                                    CONCAT('Traspaso ', alm_origen.nombre, ' → ', alm_destino.nombre, ' - ', COUNT(DISTINCT td.id_articulo), ' artículo(s)') AS descripcion,
                                    'Sistema'::text AS responsable,
                                    'almacen'::text AS tipo_responsable,
                                    alm_origen.nombre::text AS almacen_origen,
                                    alm_destino.nombre::text AS almacen_destino,
                                    COUNT(DISTINCT td.id_articulo)::int AS total_articulos,
                                    COALESCE(SUM(td.cantidad), 0)::numeric(18, 2) AS cantidad_total,
                                    t.estatus::text,
                                    t.motivo::text AS observaciones,
                                    t.fecha_traspaso AS fecha_orden
                                FROM traspasos t
                                INNER JOIN almacenes alm_origen ON t.almacen_origen = alm_origen.id_almacen
                                INNER JOIN almacenes alm_destino ON t.almacen_destino = alm_destino.id_almacen
                                LEFT JOIN traspasos_detalle td ON t.id_traspaso = td.id_traspaso
                                WHERE (@tipo_movimiento = 'todos' OR @tipo_movimiento = 'traspaso')
                                  AND (@fecha_inicio IS NULL OR t.fecha_traspaso >= @fecha_inicio)
                                  AND (@fecha_fin IS NULL OR t.fecha_traspaso <= @fecha_fin)
                                  AND (@id_almacen IS NULL OR (t.almacen_origen = @id_almacen OR t.almacen_destino = @id_almacen))
                                  AND (@id_articulo IS NULL OR td.id_articulo = @id_articulo)
                                  AND (
                                      @estatus IS NULL
                                      OR LOWER(t.estatus) = LOWER(
                                          CASE LOWER(@estatus)
                                              WHEN 'completado' THEN 'Aprobado'
                                              WHEN 'pendiente' THEN 'Pendiente'
                                              WHEN 'cancelado' THEN 'Cancelado'
                                              ELSE 'Aprobado'
                                          END
                                      )
                                  )
                                  AND (@folio IS NULL OR t.folio ILIKE '%' || @folio || '%')
                                GROUP BY t.id_traspaso, t.folio, t.fecha_traspaso, alm_origen.nombre, alm_destino.nombre, t.estatus, t.motivo
                            )
                            INSERT INTO tmp_todos_movimientos
                            SELECT * FROM Entradas
                            UNION ALL
                            SELECT * FROM SalidasCTE
                            UNION ALL
                            SELECT * FROM TraspasosCTE;";

                        using (var insertCmd = new NpgsqlCommand(insertSql, connection, transaction))
                        {
                            insertCmd.CommandTimeout = 120;
                            insertCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@fecha_inicio", NpgsqlDbType.Timestamp, request.fecha_inicio));
                            insertCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@fecha_fin", NpgsqlDbType.Timestamp, request.fecha_fin));
                            insertCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@tipo_movimiento", NpgsqlDbType.Text, tipoMov));
                            insertCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@folio", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(request.folio) ? null : request.folio));
                            insertCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_donador", NpgsqlDbType.Integer, request.id_donador));
                            insertCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_beneficiario", NpgsqlDbType.Integer, request.id_beneficiario));
                            insertCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_articulo", NpgsqlDbType.Integer, request.id_articulo));
                            insertCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, request.id_almacen));
                            insertCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@estatus", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(request.estatus) ? null : request.estatus));
                            await insertCmd.ExecuteNonQueryAsync();
                        }

                        using (var countCmd = new NpgsqlCommand("SELECT COUNT(*)::int AS total_registros FROM tmp_todos_movimientos;", connection, transaction))
                        {
                            await NpgsqlDataSetHelper.FillTableAsync(countCmd, dataSet);
                        }

                        const string pageSql = @"
                            SELECT *
                            FROM tmp_todos_movimientos
                            ORDER BY fecha_orden DESC
                            LIMIT @registros_por_pagina OFFSET @offset;";

                        using (var pageCmd = new NpgsqlCommand(pageSql, connection, transaction))
                        {
                            pageCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@registros_por_pagina", NpgsqlDbType.Integer, registrosPorPagina));
                            pageCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@offset", NpgsqlDbType.Integer, offset));
                            await NpgsqlDataSetHelper.FillTableAsync(pageCmd, dataSet);
                        }

                        await transaction.CommitAsync();
                    }
                }

                if (dataSet.Tables.Count < 2)
                {
                    return new ConsultaMovimientosResponse
                    {
                        exito = false,
                        mensaje = "No se encontraron datos",
                        error = "La consulta no retornó datos"
                    };
                }

                var totalRegistros = dataSet.Tables[0].Rows.Count > 0
                    ? Convert.ToInt32(dataSet.Tables[0].Rows[0]["total_registros"])
                    : 0;

                var movimientos = new List<MovimientoItem>();

                foreach (DataRow row in dataSet.Tables[1].Rows)
                {
                    movimientos.Add(new MovimientoItem
                    {
                        id = Convert.ToInt32(row["id"]),
                        tipo = row["tipo"].ToString(),
                        folio = row["folio"].ToString(),
                        fecha = Convert.ToDateTime(row["fecha"]),
                        descripcion = row["descripcion"].ToString(),
                        responsable = row["responsable"].ToString(),
                        tipo_responsable = row["tipo_responsable"].ToString(),
                        almacen_origen = row["almacen_origen"]?.ToString(),
                        almacen_destino = row["almacen_destino"] != DBNull.Value ? row["almacen_destino"].ToString() : null,
                        total_articulos = Convert.ToInt32(row["total_articulos"]),
                        cantidad_total = Convert.ToDecimal(row["cantidad_total"]),
                        estatus = row["estatus"].ToString(),
                        observaciones = row["observaciones"] != DBNull.Value ? row["observaciones"].ToString() : null,
                        detalles = new List<MovimientoDetalle>()
                    });
                }

                var totalPaginas = (int)Math.Ceiling((double)totalRegistros / registrosPorPagina);

                return new ConsultaMovimientosResponse
                {
                    exito = true,
                    mensaje = "Consulta realizada exitosamente",
                    data = new ConsultaMovimientosDatos
                    {
                        total_registros = totalRegistros,
                        pagina_actual = pagina,
                        total_paginas = totalPaginas,
                        registros_por_pagina = registrosPorPagina,
                        movimientos = movimientos
                    }
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al consultar movimientos");
                return new ConsultaMovimientosResponse
                {
                    exito = false,
                    mensaje = "Error al ejecutar la consulta",
                    error = ex.Message
                };
            }
        }

        #endregion

        #region Inventario por Almacén

        /// <summary>
        /// Obtiene inventario en tiempo real por almacén.
        /// Equivalente PostgreSQL de sp_Inventario_PorAlmacen.
        /// </summary>
        public async Task<InventarioAlmacenResponse> ObtenerInventarioPorAlmacenAsync(int idAlmacen, InventarioAlmacenRequest request)
        {
            if (idAlmacen <= 0)
                throw new ArgumentException("ID de almacén inválido", nameof(idAlmacen));

            _logger.LogInformation("Obteniendo inventario para almacén {IdAlmacen}", idAlmacen);

            try
            {
                request ??= new InventarioAlmacenRequest();
                string ordenarPor = (request.ordenar_por ?? "nombre").ToLowerInvariant();
                string ordenDir = (request.orden_direccion ?? "asc").ToLowerInvariant();
                var dataSet = new DataSet();

                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();

                    // Resultado 0: Información del almacén
                    using (var almCmd = new NpgsqlCommand("SELECT id_almacen, nombre FROM almacenes WHERE id_almacen = @id_almacen;", connection))
                    {
                        almCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, idAlmacen));
                        await NpgsqlDataSetHelper.FillTableAsync(almCmd, dataSet);
                    }

                    // Resultado 1: Artículos con stock calculado
                    const string invSql = @"
                        WITH InventarioCalculado AS (
                            SELECT
                                a.id_articulo,
                                a.nombre,
                                ''::text AS descripcion,
                                a.id_categoria,
                                c.nombre AS nombre_categoria,
                                COALESCE(i.cantidad, 0)::numeric(18, 2) AS stock_actual,
                                (
                                    SELECT COALESCE(SUM(dd.cantidad_recibida), 0)
                                    FROM donativos_detalle dd
                                    INNER JOIN donativos d ON dd.id_donativo = d.id_donativo
                                    WHERE dd.id_articulo = a.id_articulo
                                      AND d.id_almacen = @id_almacen
                                      AND LOWER(d.estatus) != 'cancelado'
                                )::numeric(18, 2) AS entradas_totales,
                                (
                                    SELECT COALESCE(SUM(x.cantidad_entregada), 0)
                                    FROM (
                                        SELECT COALESCE(SUM(sd.cantidad_entregada), 0) AS cantidad_entregada
                                        FROM salidas_detalle sd
                                        INNER JOIN salidas s ON sd.id_salida = s.id_salida
                                        WHERE sd.id_articulo = a.id_articulo
                                          AND s.id_almacen_origen = @id_almacen
                                        UNION ALL
                                        SELECT COALESCE(SUM(td.cantidad), 0) AS cantidad_entregada
                                        FROM traspasos_detalle td
                                        INNER JOIN traspasos t ON td.id_traspaso = t.id_traspaso
                                        WHERE td.id_articulo = a.id_articulo
                                          AND t.almacen_origen = @id_almacen
                                          AND LOWER(t.estatus) != 'cancelado'
                                    ) x
                                )::numeric(18, 2) AS salidas_totales,
                                i.fecha_ultima_entrada,
                                i.fecha_ultima_salida,
                                (
                                    SELECT COUNT(*)::int
                                    FROM movimientos_inventario mi
                                    WHERE mi.id_articulo = a.id_articulo
                                      AND mi.id_almacen = @id_almacen
                                      AND mi.fecha_movimiento >= NOW() - INTERVAL '30 days'
                                ) AS movimientos_recientes,
                                CASE
                                    WHEN COALESCE(i.cantidad, 0) < 10 AND COALESCE(i.cantidad, 0) > 0 THEN 1
                                    ELSE 0
                                END AS alerta_stock_bajo
                            FROM articulos a
                            INNER JOIN categorias c ON a.id_categoria = c.id_categoria
                            INNER JOIN inventario i ON a.id_articulo = i.id_articulo AND i.id_almacen = @id_almacen
                            WHERE a.activo = TRUE
                              AND (@busqueda IS NULL OR a.nombre ILIKE '%' || @busqueda || '%')
                              AND (@id_categoria IS NULL OR a.id_categoria = @id_categoria)
                        )
                        SELECT *
                        FROM InventarioCalculado
                        WHERE (@solo_con_stock = FALSE OR stock_actual > 0)
                        ORDER BY
                            CASE WHEN @ordenar_por = 'nombre' AND @orden_direccion = 'asc' THEN nombre END ASC,
                            CASE WHEN @ordenar_por = 'nombre' AND @orden_direccion = 'desc' THEN nombre END DESC,
                            CASE WHEN @ordenar_por = 'stock' AND @orden_direccion = 'asc' THEN stock_actual END ASC,
                            CASE WHEN @ordenar_por = 'stock' AND @orden_direccion = 'desc' THEN stock_actual END DESC,
                            CASE WHEN @ordenar_por = 'categoria' AND @orden_direccion = 'asc' THEN nombre_categoria END ASC,
                            CASE WHEN @ordenar_por = 'categoria' AND @orden_direccion = 'desc' THEN nombre_categoria END DESC;";

                    using (var invCmd = new NpgsqlCommand(invSql, connection))
                    {
                        invCmd.CommandTimeout = 120;
                        invCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, idAlmacen));
                        invCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@busqueda", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(request.busqueda) ? null : request.busqueda));
                        invCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_categoria", NpgsqlDbType.Integer, request.id_categoria));
                        invCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@solo_con_stock", NpgsqlDbType.Boolean, request.solo_con_stock));
                        invCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@ordenar_por", NpgsqlDbType.Text, ordenarPor));
                        invCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@orden_direccion", NpgsqlDbType.Text, ordenDir));
                        await NpgsqlDataSetHelper.FillTableAsync(invCmd, dataSet);
                    }

                    // Resultado 2: Resumen por categoría
                    const string catSql = @"
                        SELECT
                            c.id_categoria,
                            c.nombre AS nombre_categoria,
                            COUNT(DISTINCT a.id_articulo)::int AS total_articulos,
                            COALESCE(SUM(CASE WHEN COALESCE(i.cantidad, 0) > 0 THEN 1 ELSE 0 END), 0)::int AS articulos_con_stock,
                            COALESCE(SUM(i.cantidad), 0)::numeric(18, 2) AS stock_total
                        FROM categorias c
                        LEFT JOIN articulos a ON c.id_categoria = a.id_categoria AND a.activo = TRUE
                        LEFT JOIN inventario i ON a.id_articulo = i.id_articulo AND i.id_almacen = @id_almacen
                        GROUP BY c.id_categoria, c.nombre
                        HAVING COUNT(DISTINCT a.id_articulo) > 0
                        ORDER BY c.nombre;";

                    using (var catCmd = new NpgsqlCommand(catSql, connection))
                    {
                        catCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, idAlmacen));
                        await NpgsqlDataSetHelper.FillTableAsync(catCmd, dataSet);
                    }
                }

                if (dataSet.Tables.Count < 3 || dataSet.Tables[0].Rows.Count == 0)
                {
                    return new InventarioAlmacenResponse
                    {
                        exito = false,
                        mensaje = "No se encontraron datos del almacén",
                        error = "No se encontró el almacén especificado"
                    };
                }

                var almacenRow = dataSet.Tables[0].Rows[0];
                var almacenInfo = new AlmacenInfo
                {
                    id_almacen = Convert.ToInt32(almacenRow["id_almacen"]),
                    nombre = almacenRow["nombre"].ToString(),
                    ubicacion = null,
                    responsable = null
                };

                var articulos = new List<ArticuloInventario>();
                foreach (DataRow row in dataSet.Tables[1].Rows)
                {
                    articulos.Add(new ArticuloInventario
                    {
                        id_articulo = Convert.ToInt32(row["id_articulo"]),
                        nombre = row["nombre"].ToString(),
                        descripcion = row["descripcion"]?.ToString(),
                        categoria = new CategoriaInfo
                        {
                            id_categoria = Convert.ToInt32(row["id_categoria"]),
                            nombre = row["nombre_categoria"].ToString()
                        },
                        unidad_medida = "Unidad",
                        stock_actual = Convert.ToDecimal(row["stock_actual"]),
                        entradas_totales = Convert.ToDecimal(row["entradas_totales"]),
                        salidas_totales = Convert.ToDecimal(row["salidas_totales"]),
                        fecha_ultima_entrada = row["fecha_ultima_entrada"] != DBNull.Value
                            ? Convert.ToDateTime(row["fecha_ultima_entrada"])
                            : null,
                        fecha_ultima_salida = row["fecha_ultima_salida"] != DBNull.Value
                            ? Convert.ToDateTime(row["fecha_ultima_salida"])
                            : null,
                        movimientos_recientes = Convert.ToInt32(row["movimientos_recientes"]),
                        alerta_stock_bajo = Convert.ToInt32(row["alerta_stock_bajo"]) == 1,
                        activo = true
                    });
                }

                var resumenCategorias = new List<ResumenCategoria>();
                foreach (DataRow row in dataSet.Tables[2].Rows)
                {
                    resumenCategorias.Add(new ResumenCategoria
                    {
                        id_categoria = Convert.ToInt32(row["id_categoria"]),
                        nombre_categoria = row["nombre_categoria"].ToString(),
                        total_articulos = Convert.ToInt32(row["total_articulos"]),
                        articulos_con_stock = Convert.ToInt32(row["articulos_con_stock"]),
                        stock_total = Convert.ToDecimal(row["stock_total"])
                    });
                }

                return new InventarioAlmacenResponse
                {
                    exito = true,
                    mensaje = "Inventario obtenido correctamente",
                    data = new InventarioAlmacenDatos
                    {
                        almacen = almacenInfo,
                        total_articulos = articulos.Count,
                        total_articulos_con_stock = articulos.Count(a => a.stock_actual > 0),
                        articulos = articulos,
                        resumen_por_categoria = resumenCategorias
                    }
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener inventario del almacén {IdAlmacen}", idAlmacen);
                return new InventarioAlmacenResponse
                {
                    exito = false,
                    mensaje = "Error al obtener el inventario",
                    error = ex.Message
                };
            }
        }

        #endregion

        #region Detalle de Movimiento

        /// <summary>
        /// Obtiene detalle completo de un movimiento específico.
        /// Equivalente PostgreSQL de sp_Detalle_Movimiento.
        /// </summary>
        public async Task<DetalleMovimientoResponse> ObtenerDetalleMovimientoAsync(string tipo, int id)
        {
            if (string.IsNullOrWhiteSpace(tipo))
                throw new ArgumentException("Tipo de movimiento es requerido", nameof(tipo));

            if (id <= 0)
                throw new ArgumentException("ID de movimiento inválido", nameof(id));

            var tipoLower = tipo.ToLowerInvariant();
            var tiposPermitidos = new[] { "entrada", "salida", "traspaso" };
            if (!tiposPermitidos.Contains(tipoLower))
                throw new ArgumentException($"Tipo de movimiento inválido. Valores permitidos: {string.Join(", ", tiposPermitidos)}", nameof(tipo));

            _logger.LogInformation("Obteniendo detalle de {Tipo} con ID {Id}", tipo, id);

            try
            {
                var dataSet = new DataSet();

                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();

                    if (tipoLower == "entrada")
                    {
                        const string headerSql = @"
                            SELECT
                                d.folio,
                                d.fecha_recepcion AS fecha,
                                d.id_almacen AS almacen_origen_id,
                                alm.nombre AS almacen_origen_nombre,
                                NULL::int AS almacen_destino_id,
                                NULL::text AS almacen_destino_nombre,
                                NULL::text AS almacen_destino_ubicacion,
                                d.id_donador AS responsable_id,
                                'donador'::text AS responsable_tipo,
                                don.codigo AS responsable_codigo,
                                don.nombre AS responsable_nombre,
                                don.telefono AS responsable_telefono,
                                don.email AS responsable_email,
                                CONCAT_WS(', ', don.direccion, don.colonia, don.ciudad, don.estado) AS responsable_direccion,
                                d.estatus,
                                d.observaciones,
                                d.tipo AS tipo_movimiento,
                                d.id_usuario_registro AS usuario_id,
                                u.nombrecompleto AS usuario_nombre,
                                d.fecha_registro
                            FROM donativos d
                            INNER JOIN almacenes alm ON d.id_almacen = alm.id_almacen
                            INNER JOIN donadores don ON d.id_donador = don.id_donador
                            LEFT JOIN usuarios u ON d.id_usuario_registro = u.id_usuario
                            WHERE d.id_donativo = @id_movimiento;";

                        const string detailsSql = @"
                            SELECT
                                dd.id_donativo_detalle AS id_detalle,
                                dd.id_articulo,
                                art.nombre AS nombre_articulo,
                                cat.nombre AS categoria,
                                dd.cantidad_recibida AS cantidad,
                                dd.unidad_medida,
                                dd.valor_unitario,
                                (dd.cantidad_recibida * dd.valor_unitario) AS valor_total,
                                dd.descripcion
                            FROM donativos_detalle dd
                            INNER JOIN articulos art ON dd.id_articulo = art.id_articulo
                            LEFT JOIN categorias cat ON art.id_categoria = cat.id_categoria
                            WHERE dd.id_donativo = @id_movimiento
                            ORDER BY art.nombre;";

                        const string filesSql = @"
                            SELECT id_archivo, nombre_original, url, 0 AS tamano
                            FROM donativos_archivos
                            WHERE id_donativo = @id_movimiento AND activo = TRUE;";

                        await ExecuteDetalleQueriesAsync(connection, dataSet, id, headerSql, detailsSql, filesSql);
                    }
                    else if (tipoLower == "salida")
                    {
                        const string headerSql = @"
                            SELECT
                                s.folio,
                                s.fecha_salida AS fecha,
                                s.id_almacen_origen AS almacen_origen_id,
                                alm.nombre AS almacen_origen_nombre,
                                NULL::int AS almacen_destino_id,
                                NULL::text AS almacen_destino_nombre,
                                NULL::text AS almacen_destino_ubicacion,
                                COALESCE(s.id_beneficiario, 0) AS responsable_id,
                                'beneficiario'::text AS responsable_tipo,
                                ben.codigo AS responsable_codigo,
                                COALESCE(ben.nombre, s.recibio, '') AS responsable_nombre,
                                ben.telefono AS responsable_telefono,
                                ben.email AS responsable_email,
                                CONCAT_WS(', ', ben.direccion, ben.colonia, ben.ciudad, ben.estado) AS responsable_direccion,
                                s.estatus,
                                s.observaciones,
                                s.tipo_salida AS tipo_movimiento,
                                s.id_usuario_entrega AS usuario_id,
                                u.nombrecompleto AS usuario_nombre,
                                s.fecha_registro
                            FROM salidas s
                            INNER JOIN almacenes alm ON s.id_almacen_origen = alm.id_almacen
                            LEFT JOIN beneficiarios ben ON s.id_beneficiario = ben.id_beneficiario
                            LEFT JOIN usuarios u ON s.id_usuario_entrega = u.id_usuario
                            WHERE s.id_salida = @id_movimiento;";

                        const string detailsSql = @"
                            SELECT
                                sd.id_detalle,
                                sd.id_articulo,
                                art.nombre AS nombre_articulo,
                                cat.nombre AS categoria,
                                sd.cantidad_entregada AS cantidad,
                                sd.unidad_medida,
                                sd.valor_unitario,
                                (sd.cantidad_entregada * COALESCE(sd.valor_unitario, 0)) AS valor_total,
                                sd.observaciones AS descripcion
                            FROM salidas_detalle sd
                            INNER JOIN articulos art ON sd.id_articulo = art.id_articulo
                            LEFT JOIN categorias cat ON art.id_categoria = cat.id_categoria
                            WHERE sd.id_salida = @id_movimiento
                            ORDER BY art.nombre;";

                        const string filesSql = @"
                            SELECT id_archivo, nombre_original, url, 0 AS tamano
                            FROM salidas_archivos
                            WHERE id_salida = @id_movimiento AND activo = TRUE;";

                        await ExecuteDetalleQueriesAsync(connection, dataSet, id, headerSql, detailsSql, filesSql);
                    }
                    else
                    {
                        const string headerSql = @"
                            SELECT
                                t.folio,
                                t.fecha_traspaso AS fecha,
                                t.almacen_origen AS almacen_origen_id,
                                ao.nombre AS almacen_origen_nombre,
                                t.almacen_destino AS almacen_destino_id,
                                ad.nombre AS almacen_destino_nombre,
                                0 AS responsable_id,
                                'almacen'::text AS responsable_tipo,
                                ''::text AS responsable_codigo,
                                ad.nombre AS responsable_nombre,
                                ''::text AS responsable_telefono,
                                ''::text AS responsable_email,
                                ''::text AS responsable_direccion,
                                t.estatus,
                                t.motivo AS observaciones,
                                'traspaso'::text AS tipo_movimiento,
                                t.id_usuario_envia AS usuario_id,
                                ''::text AS usuario_nombre,
                                t.fecha_registro
                            FROM traspasos t
                            INNER JOIN almacenes ao ON t.almacen_origen = ao.id_almacen
                            INNER JOIN almacenes ad ON t.almacen_destino = ad.id_almacen
                            WHERE t.id_traspaso = @id_movimiento;";

                        const string detailsSql = @"
                            SELECT
                                td.id_detalle,
                                td.id_articulo,
                                art.nombre AS nombre_articulo,
                                cat.nombre AS categoria,
                                td.cantidad,
                                0::numeric AS valor_unitario,
                                0::numeric AS valor_total
                            FROM traspasos_detalle td
                            INNER JOIN articulos art ON td.id_articulo = art.id_articulo
                            LEFT JOIN categorias cat ON art.id_categoria = cat.id_categoria
                            WHERE td.id_traspaso = @id_movimiento
                            ORDER BY art.nombre;";

                        const string filesSql = @"
                            SELECT id_archivo, nombre_original, url, 0 AS tamano
                            FROM traspasos_archivos
                            WHERE id_traspaso = @id_movimiento AND activo = TRUE;";

                        await ExecuteDetalleQueriesAsync(connection, dataSet, id, headerSql, detailsSql, filesSql);
                    }
                }

                if (dataSet.Tables.Count < 3 || dataSet.Tables[0].Rows.Count == 0)
                {
                    return new DetalleMovimientoResponse
                    {
                        exito = false,
                        mensaje = $"No existe {tipo} con ID {id}",
                        error = "Movimiento no encontrado"
                    };
                }

                var mainRow = dataSet.Tables[0].Rows[0];

                var detalle = new DetalleMovimientoDatos
                {
                    tipo = tipo,
                    id = id,
                    folio = mainRow["folio"]?.ToString(),
                    fecha = Convert.ToDateTime(mainRow["fecha"]),
                    almacen_origen = new AlmacenDetalleInfo
                    {
                        id_almacen = Convert.ToInt32(mainRow["almacen_origen_id"]),
                        nombre = mainRow["almacen_origen_nombre"]?.ToString(),
                        ubicacion = null
                    },
                    almacen_destino = mainRow["almacen_destino_id"] != DBNull.Value
                        ? new AlmacenDetalleInfo
                        {
                            id_almacen = Convert.ToInt32(mainRow["almacen_destino_id"]),
                            nombre = mainRow["almacen_destino_nombre"]?.ToString(),
                            ubicacion = null
                        }
                        : null,
                    responsable = new ResponsableInfo
                    {
                        id = Convert.ToInt32(mainRow["responsable_id"]),
                        tipo = mainRow["responsable_tipo"]?.ToString(),
                        codigo = mainRow["responsable_codigo"] != DBNull.Value ? mainRow["responsable_codigo"].ToString() : null,
                        nombre = mainRow["responsable_nombre"]?.ToString(),
                        telefono = mainRow["responsable_telefono"] != DBNull.Value ? mainRow["responsable_telefono"].ToString() : null,
                        email = mainRow["responsable_email"] != DBNull.Value ? mainRow["responsable_email"].ToString() : null,
                        direccion = mainRow["responsable_direccion"] != DBNull.Value ? mainRow["responsable_direccion"].ToString() : null
                    },
                    estatus = mainRow["estatus"]?.ToString(),
                    observaciones = mainRow["observaciones"] != DBNull.Value ? mainRow["observaciones"].ToString() : null,
                    tipo_movimiento = mainRow["tipo_movimiento"] != DBNull.Value ? mainRow["tipo_movimiento"].ToString() : null,
                    usuario_registro = new UsuarioInfo
                    {
                        id = mainRow["usuario_id"] != DBNull.Value ? Convert.ToInt32(mainRow["usuario_id"]) : 0,
                        nombre = mainRow["usuario_nombre"] != DBNull.Value ? mainRow["usuario_nombre"].ToString() : null
                    },
                    fecha_registro = mainRow["fecha_registro"] != DBNull.Value ? Convert.ToDateTime(mainRow["fecha_registro"]) : DateTime.MinValue
                };

                detalle.detalles = new List<ArticuloDetalle>();
                decimal valorTotal = 0;

                var tablaDetalle = dataSet.Tables[1];
                bool tieneUnidadMedida = tablaDetalle.Columns.Contains("unidad_medida");
                bool tieneDescripcion = tablaDetalle.Columns.Contains("descripcion");

                foreach (DataRow row in tablaDetalle.Rows)
                {
                    var valorArticulo = row["valor_total"] != DBNull.Value ? Convert.ToDecimal(row["valor_total"]) : 0;
                    valorTotal += valorArticulo;

                    detalle.detalles.Add(new ArticuloDetalle
                    {
                        id_detalle = Convert.ToInt32(row["id_detalle"]),
                        id_articulo = Convert.ToInt32(row["id_articulo"]),
                        nombre_articulo = row["nombre_articulo"]?.ToString(),
                        categoria = row["categoria"] != DBNull.Value ? row["categoria"].ToString() : null,
                        cantidad = Convert.ToDecimal(row["cantidad"]),
                        unidad_medida = tieneUnidadMedida && row["unidad_medida"] != DBNull.Value ? row["unidad_medida"].ToString() : "Unidad",
                        valor_unitario = row["valor_unitario"] != DBNull.Value ? Convert.ToDecimal(row["valor_unitario"]) : null,
                        valor_total = row["valor_total"] != DBNull.Value ? Convert.ToDecimal(row["valor_total"]) : null,
                        descripcion = tieneDescripcion && row["descripcion"] != DBNull.Value ? row["descripcion"].ToString() : null
                    });
                }

                detalle.totales = new TotalesMovimiento
                {
                    total_articulos = detalle.detalles.Count,
                    cantidad_total = detalle.detalles.Sum(d => d.cantidad),
                    valor_total = valorTotal
                };

                detalle.archivos_adjuntos = new List<ArchivoAdjunto>();
                foreach (DataRow row in dataSet.Tables[2].Rows)
                {
                    detalle.archivos_adjuntos.Add(new ArchivoAdjunto
                    {
                        id_archivo = Convert.ToInt32(row["id_archivo"]),
                        nombre_original = row["nombre_original"]?.ToString(),
                        url = row["url"]?.ToString(),
                        tamano = 0
                    });
                }

                return new DetalleMovimientoResponse
                {
                    exito = true,
                    mensaje = "Detalle obtenido correctamente",
                    data = detalle
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener detalle de {Tipo} con ID {Id}", tipo, id);
                return new DetalleMovimientoResponse
                {
                    exito = false,
                    mensaje = "Error al obtener el detalle",
                    error = ex.Message
                };
            }
        }

        private static async Task ExecuteDetalleQueriesAsync(
            NpgsqlConnection connection,
            DataSet dataSet,
            int idMovimiento,
            params string[] queries)
        {
            foreach (var sql in queries)
            {
                using var cmd = new NpgsqlCommand(sql, connection);
                cmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_movimiento", NpgsqlDbType.Integer, idMovimiento));
                await NpgsqlDataSetHelper.FillTableAsync(cmd, dataSet);
            }
        }

        #endregion

        #region Estadísticas de Almacén

        /// <summary>
        /// Obtiene estadísticas y KPIs de un almacén.
        /// Equivalente PostgreSQL de sp_Estadisticas_Almacen.
        /// </summary>
        public async Task<EstadisticasAlmacenResponse> ObtenerEstadisticasAlmacenAsync(int idAlmacen)
        {
            if (idAlmacen <= 0)
                throw new ArgumentException("ID de almacén inválido", nameof(idAlmacen));

            _logger.LogInformation("Obteniendo estadísticas para almacén {IdAlmacen}", idAlmacen);

            try
            {
                var dataSet = new DataSet();

                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();

                    var queries = new[]
                    {
                        // 0: Información del almacén
                        @"SELECT id_almacen, nombre FROM almacenes WHERE id_almacen = @id_almacen;",

                        // 1: Resumen general
                        @"SELECT
                            (SELECT COUNT(*)::int FROM articulos WHERE activo = TRUE) AS total_articulos_catalogo,
                            (SELECT COUNT(DISTINCT id_articulo)::int FROM inventario WHERE id_almacen = @id_almacen AND cantidad > 0) AS articulos_con_stock,
                            (SELECT COUNT(*)::int FROM articulos WHERE activo = TRUE) -
                                (SELECT COUNT(DISTINCT id_articulo)::int FROM inventario WHERE id_almacen = @id_almacen AND cantidad > 0) AS articulos_sin_stock,
                            (SELECT COALESCE(SUM(cantidad), 0)::numeric(18, 2) FROM inventario WHERE id_almacen = @id_almacen) AS stock_total_general,
                            (SELECT COUNT(DISTINCT id_articulo)::int FROM inventario WHERE id_almacen = @id_almacen AND cantidad > 0 AND cantidad < 10) AS alertas_stock_bajo;",

                        // 2: Movimientos hoy y este mes
                        @"SELECT
                            (SELECT COUNT(*)::int FROM donativos
                             WHERE id_almacen = @id_almacen
                               AND fecha_recepcion::date = CURRENT_DATE
                               AND LOWER(estatus) != 'cancelado') AS entradas_hoy,
                            (SELECT COUNT(*)::int FROM salidas
                             WHERE id_almacen_origen = @id_almacen
                               AND fecha_salida::date = CURRENT_DATE
                               AND LOWER(estatus) != 'cancelada') AS salidas_hoy,
                            (SELECT COUNT(*)::int FROM traspasos
                             WHERE (almacen_origen = @id_almacen OR almacen_destino = @id_almacen)
                               AND fecha_traspaso::date = CURRENT_DATE
                               AND LOWER(estatus) != 'cancelado') AS traspasos_hoy,
                            (SELECT COUNT(*)::int FROM donativos
                             WHERE id_almacen = @id_almacen
                               AND EXTRACT(MONTH FROM fecha_recepcion) = EXTRACT(MONTH FROM CURRENT_DATE)
                               AND EXTRACT(YEAR FROM fecha_recepcion) = EXTRACT(YEAR FROM CURRENT_DATE)
                               AND LOWER(estatus) != 'cancelado') AS entradas_mes,
                            (SELECT COUNT(*)::int FROM salidas
                             WHERE id_almacen_origen = @id_almacen
                               AND EXTRACT(MONTH FROM fecha_salida) = EXTRACT(MONTH FROM CURRENT_DATE)
                               AND EXTRACT(YEAR FROM fecha_salida) = EXTRACT(YEAR FROM CURRENT_DATE)
                               AND LOWER(estatus) != 'cancelada') AS salidas_mes,
                            (SELECT COUNT(*)::int FROM traspasos
                             WHERE almacen_origen = @id_almacen
                               AND EXTRACT(MONTH FROM fecha_traspaso) = EXTRACT(MONTH FROM CURRENT_DATE)
                               AND EXTRACT(YEAR FROM fecha_traspaso) = EXTRACT(YEAR FROM CURRENT_DATE)
                               AND LOWER(estatus) != 'cancelado') AS traspasos_mes,
                            (SELECT COUNT(*)::int FROM traspasos
                             WHERE almacen_destino = @id_almacen
                               AND EXTRACT(MONTH FROM fecha_traspaso) = EXTRACT(MONTH FROM CURRENT_DATE)
                               AND EXTRACT(YEAR FROM fecha_traspaso) = EXTRACT(YEAR FROM CURRENT_DATE)
                               AND LOWER(estatus) != 'cancelado') AS traspasos_recibidos_mes,
                            (SELECT COUNT(*)::int FROM traspasos
                             WHERE (almacen_origen = @id_almacen OR almacen_destino = @id_almacen)
                               AND LOWER(estatus) = 'pendiente') AS traspasos_pendientes;",

                        // 3: Top 5 artículos con más stock
                        @"SELECT
                            i.id_articulo,
                            a.nombre,
                            i.cantidad AS stock,
                            COALESCE(
                                (SELECT dd.unidad_medida FROM donativos_detalle dd WHERE dd.id_articulo = i.id_articulo LIMIT 1),
                                'Unidad'
                            ) AS unidad
                        FROM inventario i
                        INNER JOIN articulos a ON i.id_articulo = a.id_articulo
                        WHERE i.id_almacen = @id_almacen
                          AND i.cantidad > 0
                          AND a.activo = TRUE
                        ORDER BY i.cantidad DESC
                        LIMIT 5;",

                        // 4: Top 5 artículos con menos stock (> 0)
                        @"SELECT
                            i.id_articulo,
                            a.nombre,
                            i.cantidad AS stock,
                            COALESCE(
                                (SELECT dd.unidad_medida FROM donativos_detalle dd WHERE dd.id_articulo = i.id_articulo LIMIT 1),
                                'Unidad'
                            ) AS unidad
                        FROM inventario i
                        INNER JOIN articulos a ON i.id_articulo = a.id_articulo
                        WHERE i.id_almacen = @id_almacen
                          AND i.cantidad > 0
                          AND a.activo = TRUE
                        ORDER BY i.cantidad ASC
                        LIMIT 5;",

                        // 5: Categorías con más movimiento este mes
                        @"SELECT
                            c.nombre AS categoria,
                            (SELECT COUNT(DISTINCT d.id_donativo)::int
                             FROM donativos d
                             INNER JOIN donativos_detalle dd ON d.id_donativo = dd.id_donativo
                             INNER JOIN articulos a ON dd.id_articulo = a.id_articulo
                             WHERE a.id_categoria = c.id_categoria
                               AND d.id_almacen = @id_almacen
                               AND EXTRACT(MONTH FROM d.fecha_recepcion) = EXTRACT(MONTH FROM CURRENT_DATE)
                               AND EXTRACT(YEAR FROM d.fecha_recepcion) = EXTRACT(YEAR FROM CURRENT_DATE)
                               AND LOWER(d.estatus) != 'cancelado') AS entradas,
                            (SELECT COUNT(DISTINCT s.id_salida)::int
                             FROM salidas s
                             INNER JOIN salidas_detalle sd ON s.id_salida = sd.id_salida
                             INNER JOIN articulos a ON sd.id_articulo = a.id_articulo
                             WHERE a.id_categoria = c.id_categoria
                               AND s.id_almacen_origen = @id_almacen
                               AND EXTRACT(MONTH FROM s.fecha_salida) = EXTRACT(MONTH FROM CURRENT_DATE)
                               AND EXTRACT(YEAR FROM s.fecha_salida) = EXTRACT(YEAR FROM CURRENT_DATE)
                               AND LOWER(s.estatus) != 'cancelada') AS salidas
                        FROM categorias c
                        LIMIT 5;"
                    };

                    foreach (var sql in queries)
                    {
                        using var cmd = new NpgsqlCommand(sql, connection);
                        cmd.CommandTimeout = 120;
                        cmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, idAlmacen));
                        await NpgsqlDataSetHelper.FillTableAsync(cmd, dataSet);
                    }
                }

                if (dataSet.Tables.Count < 5)
                {
                    return new EstadisticasAlmacenResponse
                    {
                        exito = false,
                        mensaje = "No se pudieron obtener las estadísticas",
                        error = "La consulta no retornó datos completos"
                    };
                }

                var datos = new EstadisticasAlmacenDatos();

                if (dataSet.Tables[0].Rows.Count > 0)
                {
                    var almRow = dataSet.Tables[0].Rows[0];
                    datos.almacen = new AlmacenInfo
                    {
                        id_almacen = Convert.ToInt32(almRow["id_almacen"]),
                        nombre = almRow["nombre"].ToString()
                    };
                }

                if (dataSet.Tables[1].Rows.Count > 0)
                {
                    var resRow = dataSet.Tables[1].Rows[0];
                    datos.resumen = new ResumenEstadisticas
                    {
                        total_articulos_catalogo = Convert.ToInt32(resRow["total_articulos_catalogo"]),
                        articulos_con_stock = Convert.ToInt32(resRow["articulos_con_stock"]),
                        articulos_sin_stock = Convert.ToInt32(resRow["articulos_sin_stock"]),
                        stock_total_general = Convert.ToDecimal(resRow["stock_total_general"]),
                        alertas_stock_bajo = Convert.ToInt32(resRow["alertas_stock_bajo"])
                    };
                }

                if (dataSet.Tables[2].Rows.Count > 0)
                {
                    var movRow = dataSet.Tables[2].Rows[0];
                    datos.movimientos_hoy = new MovimientosEstadisticas
                    {
                        entradas = Convert.ToInt32(movRow["entradas_hoy"]),
                        salidas = Convert.ToInt32(movRow["salidas_hoy"]),
                        traspasos = Convert.ToInt32(movRow["traspasos_hoy"])
                    };

                    datos.movimientos_este_mes = new MovimientosEstadisticas
                    {
                        entradas = Convert.ToInt32(movRow["entradas_mes"]),
                        salidas = Convert.ToInt32(movRow["salidas_mes"]),
                        traspasos = Convert.ToInt32(movRow["traspasos_mes"]),
                        traspasos_recibidos = Convert.ToInt32(movRow["traspasos_recibidos_mes"]),
                        traspasos_pendientes = Convert.ToInt32(movRow["traspasos_pendientes"])
                    };
                }

                datos.top5_articulos_mas_stock = new List<ArticuloRanking>();
                foreach (DataRow row in dataSet.Tables[3].Rows)
                {
                    datos.top5_articulos_mas_stock.Add(new ArticuloRanking
                    {
                        id_articulo = Convert.ToInt32(row["id_articulo"]),
                        nombre = row["nombre"].ToString(),
                        stock = Convert.ToDecimal(row["stock"]),
                        unidad = row["unidad"].ToString()
                    });
                }

                datos.top5_articulos_menos_stock = new List<ArticuloRanking>();
                foreach (DataRow row in dataSet.Tables[4].Rows)
                {
                    datos.top5_articulos_menos_stock.Add(new ArticuloRanking
                    {
                        id_articulo = Convert.ToInt32(row["id_articulo"]),
                        nombre = row["nombre"].ToString(),
                        stock = Convert.ToDecimal(row["stock"]),
                        unidad = row["unidad"].ToString()
                    });
                }

                datos.categorias_mas_movimiento = new List<CategoriaMovimiento>();
                if (dataSet.Tables.Count > 5)
                {
                    foreach (DataRow row in dataSet.Tables[5].Rows)
                    {
                        datos.categorias_mas_movimiento.Add(new CategoriaMovimiento
                        {
                            categoria = row["categoria"].ToString(),
                            entradas = Convert.ToInt32(row["entradas"]),
                            salidas = Convert.ToInt32(row["salidas"])
                        });
                    }
                }

                return new EstadisticasAlmacenResponse
                {
                    exito = true,
                    mensaje = "Estadísticas obtenidas correctamente",
                    data = datos
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener estadísticas del almacén {IdAlmacen}", idAlmacen);
                return new EstadisticasAlmacenResponse
                {
                    exito = false,
                    mensaje = "Error al obtener las estadísticas",
                    error = ex.Message
                };
            }
        }

        #endregion
    }
}

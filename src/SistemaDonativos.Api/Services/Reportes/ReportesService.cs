using apiDonativos.Models.Dtos.Reportes;
using apiDonativos.Services.Base;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;

namespace apiDonativos.Services.Reportes
{
    /// <summary>
    /// Servicio para generación de reportes sobre PostgreSQL (Npgsql).
    /// Retorna exactamente los mismos DataSets (tablas, orden y columnas) requeridos por ExcelExportService.
    /// </summary>
    public class ReportesService : InventarioServiceBase<ReportesService>, IReportesService
    {
        private readonly string _connectionString;

        public ReportesService(
            ApplicationDbContext context,
            IConfiguration configuration,
            ILogger<ReportesService> logger)
            : base(context, configuration, logger)
        {
            _connectionString = configuration.GetConnectionString("donativosCn")
                ?? throw new InvalidOperationException("Connection string 'donativosCn' no configurada");
        }

        /// <summary>
        /// Equivalente PostgreSQL de sp_Reporte_Entradas.
        /// Retorna DataSet con 2 tablas: [0] Resumen, [1] Detalle o Agrupado.
        /// </summary>
        public async Task<DataSet> ObtenerReporteEntradasAsync(ReporteEntradasDto parametros)
        {
            if (parametros == null)
                throw new ArgumentNullException(nameof(parametros), "Los parámetros del reporte son requeridos");

            _logger.LogInformation(
                "Ejecutando reporte de entradas. Fechas: {FechaInicio} - {FechaFin}, Almacén: {AlmacenId}",
                parametros.fecha_inicio,
                parametros.fecha_fin,
                parametros.id_almacen
            );

            try
            {
                int pagina = Math.Max(parametros.pagina, 1);
                int registrosPorPagina = Math.Max(parametros.registros_por_pagina, 1);
                int offset = (pagina - 1) * registrosPorPagina;
                string ordenarPor = (parametros.ordenar_por ?? "fecha_recepcion").ToLowerInvariant();
                string orden = (parametros.orden ?? "DESC").ToUpperInvariant();
                string agruparPor = string.IsNullOrWhiteSpace(parametros.agrupar_por) ? null : parametros.agrupar_por.Trim();

                const string createTempSql = @"
                    CREATE TEMP TABLE tmp_resultados_entradas (
                        id_donativo INT,
                        folio TEXT,
                        fecha_recepcion TIMESTAMP WITHOUT TIME ZONE,
                        tipo TEXT,
                        estatus TEXT,
                        id_donador INT,
                        nombre_donador TEXT,
                        tipo_donador TEXT,
                        id_almacen INT,
                        nombre_almacen TEXT,
                        id_articulo INT,
                        nombre_articulo TEXT,
                        id_categoria INT,
                        nombre_categoria TEXT,
                        cantidad_recibida NUMERIC(18, 2),
                        unidad_medida TEXT,
                        valor_unitario NUMERIC(18, 2),
                        valor_total NUMERIC(18, 2),
                        estado TEXT,
                        usuario_registro TEXT,
                        fecha_registro TIMESTAMP WITHOUT TIME ZONE
                    ) ON COMMIT DROP;";

                const string insertSql = @"
                    INSERT INTO tmp_resultados_entradas
                    SELECT
                        d.id_donativo,
                        d.folio,
                        d.fecha_recepcion,
                        d.tipo,
                        d.estatus,
                        don.id_donador,
                        don.nombre AS nombre_donador,
                        don.tipo AS tipo_donador,
                        a.id_almacen,
                        a.nombre AS nombre_almacen,
                        art.id_articulo,
                        art.nombre AS nombre_articulo,
                        cat.id_categoria,
                        cat.nombre AS nombre_categoria,
                        dd.cantidad_recibida,
                        dd.unidad_medida,
                        dd.valor_unitario,
                        (dd.cantidad_recibida * dd.valor_unitario)::numeric(18, 2) AS valor_total,
                        dd.estado,
                        u.usuario AS usuario_registro,
                        d.fecha_recepcion AS fecha_registro
                    FROM donativos d
                    INNER JOIN donativos_detalle dd ON d.id_donativo = dd.id_donativo
                    INNER JOIN donadores don ON d.id_donador = don.id_donador
                    INNER JOIN almacenes a ON d.id_almacen = a.id_almacen
                    INNER JOIN articulos art ON dd.id_articulo = art.id_articulo
                    INNER JOIN categorias cat ON art.id_categoria = cat.id_categoria
                    LEFT JOIN usuarios u ON d.id_usuario_registro = u.id_usuario
                    WHERE (@fecha_inicio IS NULL OR d.fecha_recepcion >= @fecha_inicio)
                      AND (@fecha_fin IS NULL OR d.fecha_recepcion < (@fecha_fin + INTERVAL '1 day'))
                      AND (@id_almacen IS NULL OR d.id_almacen = @id_almacen)
                      AND (@id_donador IS NULL OR d.id_donador = @id_donador)
                      AND (@id_articulo IS NULL OR dd.id_articulo = @id_articulo)
                      AND (@id_categoria IS NULL OR art.id_categoria = @id_categoria)
                      AND (@tipo IS NULL OR LOWER(d.tipo) = LOWER(@tipo))
                      AND (@estatus IS NULL OR LOWER(d.estatus) = LOWER(@estatus));";

                const string resumenSql = @"
                    SELECT
                        COUNT(DISTINCT id_donativo)::int AS total_donativos,
                        COUNT(DISTINCT id_articulo)::int AS total_articulos,
                        COALESCE(SUM(cantidad_recibida), 0)::numeric(18, 2) AS cantidad_total_recibida,
                        COALESCE(SUM(valor_total), 0)::numeric(18, 2) AS valor_total_estimado,
                        COUNT(DISTINCT id_donador)::int AS total_donadores_activos,
                        MIN(fecha_recepcion) AS periodo_inicio,
                        MAX(fecha_recepcion) AS periodo_fin
                    FROM tmp_resultados_entradas;";

                string detalleSql = agruparPor?.ToLowerInvariant() switch
                {
                    "donador" => @"
                        SELECT
                            nombre_donador AS grupo,
                            COUNT(DISTINCT id_donativo)::int AS total_donativos,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad_recibida), 0)::numeric(18, 2) AS cantidad_total,
                            COALESCE(SUM(valor_total), 0)::numeric(18, 2) AS valor_total
                        FROM tmp_resultados_entradas
                        GROUP BY nombre_donador
                        ORDER BY valor_total DESC;",
                    "categoria" => @"
                        SELECT
                            nombre_categoria AS grupo,
                            COUNT(DISTINCT id_donativo)::int AS total_donativos,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad_recibida), 0)::numeric(18, 2) AS cantidad_total,
                            COALESCE(SUM(valor_total), 0)::numeric(18, 2) AS valor_total
                        FROM tmp_resultados_entradas
                        GROUP BY nombre_categoria
                        ORDER BY valor_total DESC;",
                    "almacen" => @"
                        SELECT
                            nombre_almacen AS grupo,
                            COUNT(DISTINCT id_donativo)::int AS total_donativos,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad_recibida), 0)::numeric(18, 2) AS cantidad_total,
                            COALESCE(SUM(valor_total), 0)::numeric(18, 2) AS valor_total
                        FROM tmp_resultados_entradas
                        GROUP BY nombre_almacen
                        ORDER BY valor_total DESC;",
                    "fecha" => @"
                        SELECT
                            TO_CHAR(fecha_recepcion, 'YYYY-MM-DD') AS grupo,
                            COUNT(DISTINCT id_donativo)::int AS total_donativos,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad_recibida), 0)::numeric(18, 2) AS cantidad_total,
                            COALESCE(SUM(valor_total), 0)::numeric(18, 2) AS valor_total
                        FROM tmp_resultados_entradas
                        GROUP BY TO_CHAR(fecha_recepcion, 'YYYY-MM-DD')
                        ORDER BY grupo DESC;",
                    _ => @"
                        SELECT *, COUNT(*) OVER()::int AS total_registros
                        FROM tmp_resultados_entradas
                        ORDER BY
                            CASE WHEN @ordenar_por = 'fecha_recepcion' AND @orden = 'ASC' THEN fecha_recepcion END ASC,
                            CASE WHEN @ordenar_por = 'fecha_recepcion' AND @orden = 'DESC' THEN fecha_recepcion END DESC,
                            CASE WHEN @ordenar_por = 'folio' AND @orden = 'ASC' THEN folio END ASC,
                            CASE WHEN @ordenar_por = 'folio' AND @orden = 'DESC' THEN folio END DESC,
                            CASE WHEN @ordenar_por = 'donador' AND @orden = 'ASC' THEN nombre_donador END ASC,
                            CASE WHEN @ordenar_por = 'donador' AND @orden = 'DESC' THEN nombre_donador END DESC
                        LIMIT @registros_por_pagina OFFSET @offset;"
                };

                var insertParams = new[]
                {
                    NpgsqlDataSetHelper.Param("@fecha_inicio", NpgsqlDbType.Timestamp, parametros.fecha_inicio),
                    NpgsqlDataSetHelper.Param("@fecha_fin", NpgsqlDbType.Timestamp, parametros.fecha_fin),
                    NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, parametros.id_almacen),
                    NpgsqlDataSetHelper.Param("@id_donador", NpgsqlDbType.Integer, parametros.id_donador),
                    NpgsqlDataSetHelper.Param("@id_articulo", NpgsqlDbType.Integer, parametros.id_articulo),
                    NpgsqlDataSetHelper.Param("@id_categoria", NpgsqlDbType.Integer, parametros.id_categoria),
                    NpgsqlDataSetHelper.Param("@tipo", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(parametros.tipo) ? null : parametros.tipo),
                    NpgsqlDataSetHelper.Param("@estatus", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(parametros.estatus) ? null : parametros.estatus)
                };

                var detalleParams = string.IsNullOrEmpty(agruparPor)
                    ? new[]
                    {
                        NpgsqlDataSetHelper.Param("@ordenar_por", NpgsqlDbType.Text, ordenarPor),
                        NpgsqlDataSetHelper.Param("@orden", NpgsqlDbType.Text, orden),
                        NpgsqlDataSetHelper.Param("@registros_por_pagina", NpgsqlDbType.Integer, registrosPorPagina),
                        NpgsqlDataSetHelper.Param("@offset", NpgsqlDbType.Integer, offset)
                    }
                    : Array.Empty<NpgsqlParameter>();

                return await ExecuteTempReportAsync("ReporteEntradas", createTempSql, insertSql, insertParams, resumenSql, detalleSql, detalleParams);
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(
                    ex,
                    "Error al ejecutar reporte de entradas. Parámetros: {@Parametros}",
                    new
                    {
                        parametros.fecha_inicio,
                        parametros.fecha_fin,
                        parametros.id_almacen,
                        parametros.id_donador
                    }
                );
                throw;
            }
        }

        /// <summary>
        /// Equivalente PostgreSQL de sp_Reporte_Salidas.
        /// Retorna DataSet con 2 tablas: [0] Resumen, [1] Detalle o Agrupado.
        /// </summary>
        public async Task<DataSet> ObtenerReporteSalidasAsync(ReporteSalidasDto parametros)
        {
            if (parametros == null)
                throw new ArgumentNullException(nameof(parametros), "Los parámetros del reporte son requeridos");

            _logger.LogInformation(
                "Ejecutando reporte de salidas. Fechas: {FechaInicio} - {FechaFin}, Almacén: {AlmacenId}",
                parametros.fecha_inicio,
                parametros.fecha_fin,
                parametros.id_almacen
            );

            try
            {
                int pagina = Math.Max(parametros.pagina, 1);
                int registrosPorPagina = Math.Max(parametros.registros_por_pagina, 1);
                int offset = (pagina - 1) * registrosPorPagina;
                string agruparPor = string.IsNullOrWhiteSpace(parametros.agrupar_por) ? null : parametros.agrupar_por.Trim();

                const string createTempSql = @"
                    CREATE TEMP TABLE tmp_resultados_salidas (
                        id_salida INT,
                        folio TEXT,
                        fecha_salida TIMESTAMP WITHOUT TIME ZONE,
                        tipo_salida TEXT,
                        estatus TEXT,
                        id_beneficiario INT,
                        nombre_beneficiario TEXT,
                        tipo_beneficiario TEXT,
                        id_almacen INT,
                        nombre_almacen TEXT,
                        id_articulo INT,
                        nombre_articulo TEXT,
                        id_categoria INT,
                        nombre_categoria TEXT,
                        cantidad_entregada NUMERIC(18, 2),
                        unidad_medida TEXT,
                        valor_unitario_estimado NUMERIC(18, 2),
                        valor_total_estimado NUMERIC(18, 2),
                        usuario_registro TEXT,
                        fecha_registro TIMESTAMP WITHOUT TIME ZONE,
                        observaciones TEXT
                    ) ON COMMIT DROP;";

                const string insertSql = @"
                    INSERT INTO tmp_resultados_salidas
                    SELECT
                        s.id_salida,
                        s.folio,
                        s.fecha_salida,
                        s.tipo_salida,
                        s.estatus,
                        b.id_beneficiario,
                        b.nombre AS nombre_beneficiario,
                        b.tipo AS tipo_beneficiario,
                        a.id_almacen,
                        a.nombre AS nombre_almacen,
                        art.id_articulo,
                        art.nombre AS nombre_articulo,
                        cat.id_categoria,
                        cat.nombre AS nombre_categoria,
                        sd.cantidad_entregada,
                        sd.unidad_medida,
                        sd.valor_unitario AS valor_unitario_estimado,
                        (sd.cantidad_entregada * sd.valor_unitario)::numeric(18, 2) AS valor_total_estimado,
                        u.usuario AS usuario_registro,
                        s.fecha_registro AS fecha_registro,
                        s.observaciones
                    FROM salidas s
                    INNER JOIN salidas_detalle sd ON s.id_salida = sd.id_salida
                    LEFT JOIN beneficiarios b ON s.id_beneficiario = b.id_beneficiario
                    INNER JOIN almacenes a ON s.id_almacen_origen = a.id_almacen
                    INNER JOIN articulos art ON sd.id_articulo = art.id_articulo
                    INNER JOIN categorias cat ON art.id_categoria = cat.id_categoria
                    LEFT JOIN usuarios u ON s.id_usuario_entrega = u.id_usuario
                    WHERE (@fecha_inicio IS NULL OR s.fecha_salida >= @fecha_inicio)
                      AND (@fecha_fin IS NULL OR s.fecha_salida < (@fecha_fin + INTERVAL '1 day'))
                      AND (@id_almacen IS NULL OR s.id_almacen_origen = @id_almacen)
                      AND (@id_beneficiario IS NULL OR s.id_beneficiario = @id_beneficiario)
                      AND (@id_articulo IS NULL OR sd.id_articulo = @id_articulo)
                      AND (@id_categoria IS NULL OR art.id_categoria = @id_categoria)
                      AND (@tipo_salida IS NULL OR LOWER(s.tipo_salida) = LOWER(@tipo_salida))
                      AND (@estatus IS NULL OR LOWER(s.estatus) = LOWER(@estatus));";

                const string resumenSql = @"
                    SELECT
                        COUNT(DISTINCT id_salida)::int AS total_salidas,
                        COUNT(DISTINCT id_articulo)::int AS total_articulos_entregados,
                        COALESCE(SUM(cantidad_entregada), 0)::numeric(18, 2) AS cantidad_total_entregada,
                        COALESCE(SUM(valor_total_estimado), 0)::numeric(18, 2) AS valor_total_entregado,
                        COUNT(DISTINCT id_beneficiario)::int AS total_beneficiarios_atendidos,
                        MIN(fecha_salida) AS periodo_inicio,
                        MAX(fecha_salida) AS periodo_fin
                    FROM tmp_resultados_salidas;";

                string detalleSql = agruparPor?.ToLowerInvariant() switch
                {
                    "beneficiario" => @"
                        SELECT
                            nombre_beneficiario AS grupo,
                            COUNT(DISTINCT id_salida)::int AS total_salidas,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad_entregada), 0)::numeric(18, 2) AS cantidad_total,
                            COALESCE(SUM(valor_total_estimado), 0)::numeric(18, 2) AS valor_total
                        FROM tmp_resultados_salidas
                        GROUP BY nombre_beneficiario
                        ORDER BY valor_total DESC;",
                    "categoria" => @"
                        SELECT
                            nombre_categoria AS grupo,
                            COUNT(DISTINCT id_salida)::int AS total_salidas,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad_entregada), 0)::numeric(18, 2) AS cantidad_total,
                            COALESCE(SUM(valor_total_estimado), 0)::numeric(18, 2) AS valor_total
                        FROM tmp_resultados_salidas
                        GROUP BY nombre_categoria
                        ORDER BY valor_total DESC;",
                    _ => @"
                        SELECT *, COUNT(*) OVER()::int AS total_registros
                        FROM tmp_resultados_salidas
                        ORDER BY fecha_salida DESC
                        LIMIT @registros_por_pagina OFFSET @offset;"
                };

                var insertParams = new[]
                {
                    NpgsqlDataSetHelper.Param("@fecha_inicio", NpgsqlDbType.Timestamp, parametros.fecha_inicio),
                    NpgsqlDataSetHelper.Param("@fecha_fin", NpgsqlDbType.Timestamp, parametros.fecha_fin),
                    NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, parametros.id_almacen),
                    NpgsqlDataSetHelper.Param("@id_beneficiario", NpgsqlDbType.Integer, parametros.id_beneficiario),
                    NpgsqlDataSetHelper.Param("@id_articulo", NpgsqlDbType.Integer, parametros.id_articulo),
                    NpgsqlDataSetHelper.Param("@id_categoria", NpgsqlDbType.Integer, parametros.id_categoria),
                    NpgsqlDataSetHelper.Param("@tipo_salida", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(parametros.tipo_salida) ? null : parametros.tipo_salida),
                    NpgsqlDataSetHelper.Param("@estatus", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(parametros.estatus) ? null : parametros.estatus)
                };

                var detalleParams = string.IsNullOrEmpty(agruparPor)
                    ? new[]
                    {
                        NpgsqlDataSetHelper.Param("@registros_por_pagina", NpgsqlDbType.Integer, registrosPorPagina),
                        NpgsqlDataSetHelper.Param("@offset", NpgsqlDbType.Integer, offset)
                    }
                    : Array.Empty<NpgsqlParameter>();

                return await ExecuteTempReportAsync("ReporteSalidas", createTempSql, insertSql, insertParams, resumenSql, detalleSql, detalleParams);
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(
                    ex,
                    "Error al ejecutar reporte de salidas. Parámetros: {@Parametros}",
                    new
                    {
                        parametros.fecha_inicio,
                        parametros.fecha_fin,
                        parametros.id_almacen,
                        parametros.id_beneficiario
                    }
                );
                throw;
            }
        }

        /// <summary>
        /// Equivalente PostgreSQL de sp_Reporte_Traspasos.
        /// Retorna DataSet con 2 tablas: [0] Resumen, [1] Detalle o Agrupado.
        /// </summary>
        public async Task<DataSet> ObtenerReporteTraspasosAsync(ReporteTraspasosDto parametros)
        {
            if (parametros == null)
                throw new ArgumentNullException(nameof(parametros), "Los parámetros del reporte son requeridos");

            _logger.LogInformation(
                "Ejecutando reporte de traspasos. Fechas: {FechaInicio} - {FechaFin}, Origen: {OrigenId}, Destino: {DestinoId}",
                parametros.fecha_inicio,
                parametros.fecha_fin,
                parametros.id_almacen_origen,
                parametros.id_almacen_destino
            );

            try
            {
                int pagina = Math.Max(parametros.pagina, 1);
                int registrosPorPagina = Math.Max(parametros.registros_por_pagina, 1);
                int offset = (pagina - 1) * registrosPorPagina;
                string agruparPor = string.IsNullOrWhiteSpace(parametros.agrupar_por) ? null : parametros.agrupar_por.Trim();

                const string createTempSql = @"
                    CREATE TEMP TABLE tmp_resultados_traspasos (
                        id_traspaso INT,
                        folio TEXT,
                        fecha_traspaso TIMESTAMP WITHOUT TIME ZONE,
                        fecha_recibido TIMESTAMP WITHOUT TIME ZONE,
                        estatus TEXT,
                        id_almacen_origen INT,
                        nombre_almacen_origen TEXT,
                        id_almacen_destino INT,
                        nombre_almacen_destino TEXT,
                        id_articulo INT,
                        nombre_articulo TEXT,
                        id_categoria INT,
                        nombre_categoria TEXT,
                        cantidad NUMERIC(18, 2),
                        usuario_envio TEXT,
                        usuario_recepcion TEXT,
                        fecha_registro TIMESTAMP WITHOUT TIME ZONE,
                        motivo TEXT
                    ) ON COMMIT DROP;";

                const string insertSql = @"
                    INSERT INTO tmp_resultados_traspasos
                    SELECT
                        t.id_traspaso,
                        t.folio,
                        t.fecha_traspaso,
                        t.fecha_recibido,
                        t.estatus,
                        ao.id_almacen AS id_almacen_origen,
                        ao.nombre AS nombre_almacen_origen,
                        ad.id_almacen AS id_almacen_destino,
                        ad.nombre AS nombre_almacen_destino,
                        art.id_articulo,
                        art.nombre AS nombre_articulo,
                        cat.id_categoria,
                        cat.nombre AS nombre_categoria,
                        td.cantidad,
                        ue.usuario AS usuario_envio,
                        ur.usuario AS usuario_recepcion,
                        t.fecha_registro AS fecha_registro,
                        t.motivo
                    FROM traspasos t
                    INNER JOIN traspasos_detalle td ON t.id_traspaso = td.id_traspaso
                    INNER JOIN almacenes ao ON t.almacen_origen = ao.id_almacen
                    INNER JOIN almacenes ad ON t.almacen_destino = ad.id_almacen
                    INNER JOIN articulos art ON td.id_articulo = art.id_articulo
                    INNER JOIN categorias cat ON art.id_categoria = cat.id_categoria
                    LEFT JOIN usuarios ue ON t.id_usuario_envia = ue.id_usuario
                    LEFT JOIN usuarios ur ON t.id_usuario_recibe = ur.id_usuario
                    WHERE (@fecha_inicio IS NULL OR t.fecha_traspaso >= @fecha_inicio)
                      AND (@fecha_fin IS NULL OR t.fecha_traspaso < (@fecha_fin + INTERVAL '1 day'))
                      AND (@id_almacen_origen IS NULL OR t.almacen_origen = @id_almacen_origen)
                      AND (@id_almacen_destino IS NULL OR t.almacen_destino = @id_almacen_destino)
                      AND (@id_articulo IS NULL OR td.id_articulo = @id_articulo)
                      AND (@id_categoria IS NULL OR art.id_categoria = @id_categoria)
                      AND (@estatus IS NULL OR LOWER(t.estatus) = LOWER(@estatus));";

                const string resumenSql = @"
                    SELECT
                        COUNT(DISTINCT id_traspaso)::int AS total_traspasos,
                        COUNT(DISTINCT id_articulo)::int AS total_articulos_traspasados,
                        COALESCE(SUM(cantidad), 0)::numeric(18, 2) AS cantidad_total,
                        COUNT(DISTINCT id_almacen_origen)::int AS total_almacenes_origen,
                        COUNT(DISTINCT id_almacen_destino)::int AS total_almacenes_destino,
                        MIN(fecha_traspaso) AS periodo_inicio,
                        MAX(fecha_traspaso) AS periodo_fin
                    FROM tmp_resultados_traspasos;";

                string detalleSql = agruparPor?.ToLowerInvariant() switch
                {
                    "almacenorigen" => @"
                        SELECT
                            nombre_almacen_origen AS grupo,
                            COUNT(DISTINCT id_traspaso)::int AS total_traspasos,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad), 0)::numeric(18, 2) AS cantidad_total
                        FROM tmp_resultados_traspasos
                        GROUP BY nombre_almacen_origen
                        ORDER BY cantidad_total DESC;",
                    "almacendestino" => @"
                        SELECT
                            nombre_almacen_destino AS grupo,
                            COUNT(DISTINCT id_traspaso)::int AS total_traspasos,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad), 0)::numeric(18, 2) AS cantidad_total
                        FROM tmp_resultados_traspasos
                        GROUP BY nombre_almacen_destino
                        ORDER BY cantidad_total DESC;",
                    _ => @"
                        SELECT *, COUNT(*) OVER()::int AS total_registros
                        FROM tmp_resultados_traspasos
                        ORDER BY fecha_traspaso DESC
                        LIMIT @registros_por_pagina OFFSET @offset;"
                };

                var insertParams = new[]
                {
                    NpgsqlDataSetHelper.Param("@fecha_inicio", NpgsqlDbType.Timestamp, parametros.fecha_inicio),
                    NpgsqlDataSetHelper.Param("@fecha_fin", NpgsqlDbType.Timestamp, parametros.fecha_fin),
                    NpgsqlDataSetHelper.Param("@id_almacen_origen", NpgsqlDbType.Integer, parametros.id_almacen_origen),
                    NpgsqlDataSetHelper.Param("@id_almacen_destino", NpgsqlDbType.Integer, parametros.id_almacen_destino),
                    NpgsqlDataSetHelper.Param("@id_articulo", NpgsqlDbType.Integer, parametros.id_articulo),
                    NpgsqlDataSetHelper.Param("@id_categoria", NpgsqlDbType.Integer, parametros.id_categoria),
                    NpgsqlDataSetHelper.Param("@estatus", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(parametros.estatus) ? null : parametros.estatus)
                };

                var detalleParams = string.IsNullOrEmpty(agruparPor)
                    ? new[]
                    {
                        NpgsqlDataSetHelper.Param("@registros_por_pagina", NpgsqlDbType.Integer, registrosPorPagina),
                        NpgsqlDataSetHelper.Param("@offset", NpgsqlDbType.Integer, offset)
                    }
                    : Array.Empty<NpgsqlParameter>();

                return await ExecuteTempReportAsync("ReporteTraspasos", createTempSql, insertSql, insertParams, resumenSql, detalleSql, detalleParams);
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(
                    ex,
                    "Error al ejecutar reporte de traspasos. Parámetros: {@Parametros}",
                    new
                    {
                        parametros.fecha_inicio,
                        parametros.fecha_fin,
                        parametros.id_almacen_origen,
                        parametros.id_almacen_destino
                    }
                );
                throw;
            }
        }

        /// <summary>
        /// Equivalente PostgreSQL de sp_Reporte_Existencias.
        /// Retorna DataSet con 2 tablas: [0] Resumen, [1] Detalle o Agrupado.
        /// </summary>
        public async Task<DataSet> ObtenerReporteExistenciasAsync(ReporteExistenciasDto parametros)
        {
            if (parametros == null)
                throw new ArgumentNullException(nameof(parametros), "Los parámetros del reporte son requeridos");

            _logger.LogInformation(
                "Ejecutando reporte de existencias. Almacén: {AlmacenId}, FechaCorte: {FechaCorte}, SinExistencia: {SinExistencia}, StockBajo: {StockBajo}",
                parametros.id_almacen,
                parametros.fecha_corte,
                parametros.solo_sin_existencia,
                parametros.solo_stock_bajo
            );

            try
            {
                int pagina = Math.Max(parametros.pagina, 1);
                int registrosPorPagina = Math.Max(parametros.registros_por_pagina, 1);
                int offset = (pagina - 1) * registrosPorPagina;
                DateTime fechaCorte = parametros.fecha_corte ?? DateTime.Now;
                string agruparPor = string.IsNullOrWhiteSpace(parametros.agrupar_por) ? null : parametros.agrupar_por.Trim();
                string ordenarPor = (parametros.ordenar_por ?? "Nombre").ToLowerInvariant();
                string orden = (parametros.orden ?? "ASC").ToUpperInvariant();

                const string createTempSql = @"
                    CREATE TEMP TABLE tmp_resultados_existencias (
                        id_inventario INT,
                        id_almacen INT,
                        nombre_almacen TEXT,
                        id_articulo INT,
                        nombre_articulo TEXT,
                        id_categoria INT,
                        nombre_categoria TEXT,
                        cantidad_actual NUMERIC(18, 2),
                        fecha_ultima_entrada TIMESTAMP WITHOUT TIME ZONE,
                        fecha_ultima_salida TIMESTAMP WITHOUT TIME ZONE,
                        dias_sin_movimiento INT,
                        valor_unitario_promedio NUMERIC(18, 2),
                        valor_total_existencia NUMERIC(18, 2),
                        fecha_actualizacion TIMESTAMP WITHOUT TIME ZONE
                    ) ON COMMIT DROP;";

                const string insertSql = @"
                    INSERT INTO tmp_resultados_existencias
                    SELECT
                        i.id_inventario,
                        a.id_almacen,
                        a.nombre AS nombre_almacen,
                        art.id_articulo,
                        art.nombre AS nombre_articulo,
                        cat.id_categoria,
                        cat.nombre AS nombre_categoria,
                        i.cantidad AS cantidad_actual,
                        i.fecha_ultima_entrada,
                        i.fecha_ultima_salida,
                        (@fecha_corte::date - (
                            CASE
                                WHEN i.fecha_ultima_salida > i.fecha_ultima_entrada THEN i.fecha_ultima_salida
                                WHEN i.fecha_ultima_entrada IS NOT NULL THEN i.fecha_ultima_entrada
                                ELSE COALESCE(i.fecha_actualizacion, @fecha_corte)
                            END
                        )::date)::int AS dias_sin_movimiento,
                        (
                            SELECT AVG(dd.valor_unitario)::numeric(18, 2)
                            FROM donativos_detalle dd
                            WHERE dd.id_articulo = art.id_articulo AND dd.valor_unitario > 0
                        ) AS valor_unitario_promedio,
                        (
                            i.cantidad * COALESCE(
                                (
                                    SELECT AVG(dd.valor_unitario)
                                    FROM donativos_detalle dd
                                    WHERE dd.id_articulo = art.id_articulo AND dd.valor_unitario > 0
                                ),
                                0
                            )
                        )::numeric(18, 2) AS valor_total_existencia,
                        i.fecha_actualizacion
                    FROM inventario i
                    INNER JOIN almacenes a ON i.id_almacen = a.id_almacen
                    INNER JOIN articulos art ON i.id_articulo = art.id_articulo
                    INNER JOIN categorias cat ON art.id_categoria = cat.id_categoria
                    WHERE (@id_almacen IS NULL OR i.id_almacen = @id_almacen)
                      AND (@id_articulo IS NULL OR i.id_articulo = @id_articulo)
                      AND (@id_categoria IS NULL OR art.id_categoria = @id_categoria)
                      AND (@cantidad_minima IS NULL OR i.cantidad >= @cantidad_minima)
                      AND (@cantidad_maxima IS NULL OR i.cantidad <= @cantidad_maxima)
                      AND (@solo_sin_existencia = FALSE OR i.cantidad = 0);";

                const string resumenSql = @"
                    SELECT
                        COUNT(DISTINCT id_almacen)::int AS total_almacenes,
                        COUNT(DISTINCT id_articulo)::int AS total_articulos_diferentes,
                        COALESCE(SUM(CASE WHEN cantidad_actual > 0 THEN 1 ELSE 0 END), 0)::int AS total_articulos_con_existencia,
                        COALESCE(SUM(CASE WHEN cantidad_actual = 0 THEN 1 ELSE 0 END), 0)::int AS total_articulos_sin_existencia,
                        COALESCE(SUM(cantidad_actual), 0)::numeric(18, 2) AS cantidad_total_existencia,
                        COALESCE(SUM(valor_total_existencia), 0)::numeric(18, 2) AS valor_total_inventario
                    FROM tmp_resultados_existencias;";

                string detalleSql = agruparPor?.ToLowerInvariant() switch
                {
                    "almacen" => @"
                        SELECT
                            nombre_almacen AS grupo,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad_actual), 0)::numeric(18, 2) AS cantidad_total,
                            COALESCE(SUM(valor_total_existencia), 0)::numeric(18, 2) AS valor_total,
                            COALESCE(SUM(CASE WHEN cantidad_actual = 0 THEN 1 ELSE 0 END), 0)::int AS articulos_sin_existencia
                        FROM tmp_resultados_existencias
                        GROUP BY nombre_almacen
                        ORDER BY valor_total DESC;",
                    "categoria" => @"
                        SELECT
                            nombre_categoria AS grupo,
                            COUNT(DISTINCT id_articulo)::int AS total_articulos,
                            COALESCE(SUM(cantidad_actual), 0)::numeric(18, 2) AS cantidad_total,
                            COALESCE(SUM(valor_total_existencia), 0)::numeric(18, 2) AS valor_total,
                            COALESCE(SUM(CASE WHEN cantidad_actual = 0 THEN 1 ELSE 0 END), 0)::int AS articulos_sin_existencia
                        FROM tmp_resultados_existencias
                        GROUP BY nombre_categoria
                        ORDER BY valor_total DESC;",
                    _ => @"
                        SELECT *, COUNT(*) OVER()::int AS total_registros
                        FROM tmp_resultados_existencias
                        ORDER BY
                            CASE WHEN @ordenar_por IN ('nombre', 'nombre_articulo') AND @orden = 'ASC' THEN nombre_articulo END ASC,
                            CASE WHEN @ordenar_por IN ('nombre', 'nombre_articulo') AND @orden = 'DESC' THEN nombre_articulo END DESC,
                            CASE WHEN @ordenar_por IN ('cantidad', 'cantidad_actual') AND @orden = 'ASC' THEN cantidad_actual END ASC,
                            CASE WHEN @ordenar_por IN ('cantidad', 'cantidad_actual') AND @orden = 'DESC' THEN cantidad_actual END DESC,
                            CASE WHEN @ordenar_por IN ('categoria', 'nombre_categoria') AND @orden = 'ASC' THEN nombre_categoria END ASC,
                            CASE WHEN @ordenar_por IN ('categoria', 'nombre_categoria') AND @orden = 'DESC' THEN nombre_categoria END DESC,
                            CASE WHEN @ordenar_por IN ('ultimaentrada', 'fecha_ultima_entrada') AND @orden = 'ASC' THEN fecha_ultima_entrada END ASC,
                            CASE WHEN @ordenar_por IN ('ultimaentrada', 'fecha_ultima_entrada') AND @orden = 'DESC' THEN fecha_ultima_entrada END DESC
                        LIMIT @registros_por_pagina OFFSET @offset;"
                };

                var insertParams = new[]
                {
                    NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, parametros.id_almacen),
                    NpgsqlDataSetHelper.Param("@id_articulo", NpgsqlDbType.Integer, parametros.id_articulo),
                    NpgsqlDataSetHelper.Param("@id_categoria", NpgsqlDbType.Integer, parametros.id_categoria),
                    NpgsqlDataSetHelper.Param("@cantidad_minima", NpgsqlDbType.Numeric, parametros.cantidad_minima),
                    NpgsqlDataSetHelper.Param("@cantidad_maxima", NpgsqlDbType.Numeric, parametros.cantidad_maxima),
                    NpgsqlDataSetHelper.Param("@solo_sin_existencia", NpgsqlDbType.Boolean, parametros.solo_sin_existencia),
                    NpgsqlDataSetHelper.Param("@fecha_corte", NpgsqlDbType.Timestamp, fechaCorte)
                };

                var detalleParams = string.IsNullOrEmpty(agruparPor)
                    ? new[]
                    {
                        NpgsqlDataSetHelper.Param("@ordenar_por", NpgsqlDbType.Text, ordenarPor),
                        NpgsqlDataSetHelper.Param("@orden", NpgsqlDbType.Text, orden),
                        NpgsqlDataSetHelper.Param("@registros_por_pagina", NpgsqlDbType.Integer, registrosPorPagina),
                        NpgsqlDataSetHelper.Param("@offset", NpgsqlDbType.Integer, offset)
                    }
                    : Array.Empty<NpgsqlParameter>();

                return await ExecuteTempReportAsync("ReporteExistencias", createTempSql, insertSql, insertParams, resumenSql, detalleSql, detalleParams);
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(
                    ex,
                    "Error al ejecutar reporte de existencias. Parámetros: {@Parametros}",
                    new
                    {
                        parametros.id_almacen,
                        parametros.fecha_corte,
                        parametros.solo_sin_existencia
                    }
                );
                throw;
            }
        }

        /// <summary>
        /// Equivalente PostgreSQL de sp_Kardex_Inventario.
        /// ORDEN INVERTIDO preservado: [0] Movimientos, [1] Resumen.
        /// </summary>
        public async Task<DataSet> ObtenerKardexInventarioAsync(ReporteKardexDto parametros)
        {
            if (parametros == null)
                throw new ArgumentNullException(nameof(parametros), "Los parámetros del reporte son requeridos");

            if (parametros.id_almacen <= 0)
                throw new ArgumentException("El almacén es requerido", nameof(parametros.id_almacen));

            if (parametros.id_articulo <= 0)
                throw new ArgumentException("El artículo es requerido", nameof(parametros.id_articulo));

            _logger.LogInformation(
                "Ejecutando Kardex de inventario. Almacén: {AlmacenId}, Artículo: {ArticuloId}, Fechas: {FechaInicio} - {FechaFin}",
                parametros.id_almacen,
                parametros.id_articulo,
                parametros.fecha_inicio,
                parametros.fecha_fin
            );

            var dataSet = new DataSet();
            DateTime fechaFin = parametros.fecha_fin ?? DateTime.Now;

            try
            {
                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();

                    decimal saldoInicial = 0m;
                    if (parametros.fecha_inicio.HasValue)
                    {
                        const string saldoSql = @"
                            SELECT COALESCE(SUM(
                                CASE
                                    WHEN tipo_movimiento IN ('Traspaso-Entrada', 'Traspaso-Cancelado-Entrada', 'Donativo') THEN cantidad
                                    WHEN tipo_movimiento LIKE '%Salida' THEN -cantidad
                                    ELSE 0
                                END
                            ), 0)::numeric(18, 2)
                            FROM movimientos_inventario
                            WHERE id_almacen = @id_almacen
                              AND id_articulo = @id_articulo
                              AND fecha_movimiento < @fecha_inicio;";

                        using var saldoCmd = new NpgsqlCommand(saldoSql, connection);
                        saldoCmd.CommandTimeout = 120;
                        saldoCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, parametros.id_almacen));
                        saldoCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_articulo", NpgsqlDbType.Integer, parametros.id_articulo));
                        saldoCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@fecha_inicio", NpgsqlDbType.Timestamp, parametros.fecha_inicio.Value));

                        var scalar = await saldoCmd.ExecuteScalarAsync();
                        saldoInicial = scalar != null && scalar != DBNull.Value ? Convert.ToDecimal(scalar) : 0m;
                    }

                    // Tabla 0: Movimientos con saldo acumulado
                    const string movimientosSql = @"
                        SELECT
                            m.id_movimiento,
                            m.fecha_movimiento,
                            m.tipo_movimiento,
                            m.cantidad,
                            CASE
                                WHEN m.id_donativo IS NOT NULL THEN d.folio
                                WHEN m.id_salida IS NOT NULL THEN s.folio
                                WHEN m.id_traspaso IS NOT NULL THEN t.folio
                                ELSE NULL
                            END AS folio_documento,
                            u.usuario AS usuario_registro,
                            (
                                @saldo_inicial + SUM(
                                    CASE
                                        WHEN m.tipo_movimiento IN ('Salida-Eliminada', 'Traspaso-Cancelado-Salida', 'Traspaso-Entrada', 'Donativo') THEN m.cantidad
                                        WHEN m.tipo_movimiento IN ('Donativo-Eliminado', 'Salida', 'Traspaso-Cancelado-Entrada', 'Traspaso-Salida') THEN -(m.cantidad * -1)
                                        ELSE 0
                                    END
                                ) OVER (ORDER BY m.fecha_movimiento, m.id_movimiento)
                            )::numeric(18, 2) AS saldo
                        FROM movimientos_inventario m
                        LEFT JOIN donativos d ON m.id_donativo = d.id_donativo
                        LEFT JOIN salidas s ON m.id_salida = s.id_salida
                        LEFT JOIN traspasos t ON m.id_traspaso = t.id_traspaso
                        LEFT JOIN usuarios u ON m.id_usuario = u.id_usuario
                        WHERE m.id_almacen = @id_almacen
                          AND m.id_articulo = @id_articulo
                          AND (@fecha_inicio IS NULL OR m.fecha_movimiento::date >= @fecha_inicio::date)
                          AND m.fecha_movimiento::date <= @fecha_fin::date
                        ORDER BY m.fecha_movimiento, m.id_movimiento;";

                    using (var movCmd = new NpgsqlCommand(movimientosSql, connection))
                    {
                        movCmd.CommandTimeout = 120;
                        movCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@saldo_inicial", NpgsqlDbType.Numeric, saldoInicial));
                        movCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, parametros.id_almacen));
                        movCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_articulo", NpgsqlDbType.Integer, parametros.id_articulo));
                        movCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@fecha_inicio", NpgsqlDbType.Timestamp, parametros.fecha_inicio));
                        movCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@fecha_fin", NpgsqlDbType.Timestamp, fechaFin));
                        await NpgsqlDataSetHelper.FillTableAsync(movCmd, dataSet);
                    }

                    // Tabla 1: Resumen del Kardex
                    const string resumenSql = @"
                        SELECT
                            @saldo_inicial::numeric(18, 2) AS saldo_inicial,
                            COALESCE(SUM(
                                CASE
                                    WHEN tipo_movimiento IN ('Salida-Eliminada', 'Traspaso-Cancelado-Salida', 'Traspaso-Entrada', 'Donativo') THEN cantidad
                                    ELSE 0
                                END
                            ), 0)::numeric(18, 2) AS total_entradas,
                            COALESCE(SUM(
                                CASE
                                    WHEN tipo_movimiento IN ('Donativo-Eliminado', 'Salida', 'Traspaso-Cancelado-Entrada', 'Traspaso-Salida') THEN (cantidad * -1)
                                    ELSE 0
                                END
                            ), 0)::numeric(18, 2) AS total_salidas,
                            (
                                @saldo_inicial + COALESCE(SUM(
                                    CASE
                                        WHEN tipo_movimiento IN ('Salida-Eliminada', 'Traspaso-Cancelado-Salida', 'Traspaso-Entrada', 'Donativo') THEN cantidad
                                        WHEN tipo_movimiento IN ('Donativo-Eliminado', 'Salida', 'Traspaso-Cancelado-Entrada', 'Traspaso-Salida') THEN -(cantidad * -1)
                                        ELSE 0
                                    END
                                ), 0)
                            )::numeric(18, 2) AS saldo_final
                        FROM movimientos_inventario
                        WHERE id_almacen = @id_almacen
                          AND id_articulo = @id_articulo
                          AND (@fecha_inicio IS NULL OR fecha_movimiento::date >= @fecha_inicio::date)
                          AND fecha_movimiento::date <= @fecha_fin::date;";

                    using (var resCmd = new NpgsqlCommand(resumenSql, connection))
                    {
                        resCmd.CommandTimeout = 120;
                        resCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@saldo_inicial", NpgsqlDbType.Numeric, saldoInicial));
                        resCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_almacen", NpgsqlDbType.Integer, parametros.id_almacen));
                        resCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@id_articulo", NpgsqlDbType.Integer, parametros.id_articulo));
                        resCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@fecha_inicio", NpgsqlDbType.Timestamp, parametros.fecha_inicio));
                        resCmd.Parameters.Add(NpgsqlDataSetHelper.Param("@fecha_fin", NpgsqlDbType.Timestamp, fechaFin));
                        await NpgsqlDataSetHelper.FillTableAsync(resCmd, dataSet);
                    }
                }

                _logger.LogInformation(
                    "Kardex ejecutado exitosamente. ResultSets: {Cantidad}",
                    dataSet.Tables.Count
                );

                return dataSet;
            }
            catch (NpgsqlException pgEx)
            {
                throw WrapNpgsqlException("KardexInventario", pgEx);
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw WrapUnexpectedException("KardexInventario", ex);
            }
        }

        private async Task<DataSet> ExecuteTempReportAsync(
            string reportName,
            string createTempSql,
            string insertSql,
            IEnumerable<NpgsqlParameter> insertParameters,
            string resumenSql,
            string detalleSql,
            IEnumerable<NpgsqlParameter> detalleParameters)
        {
            var dataSet = new DataSet();

            try
            {
                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();
                    using (var transaction = await connection.BeginTransactionAsync())
                    {
                        using (var createCmd = new NpgsqlCommand(createTempSql, connection, transaction))
                        {
                            await createCmd.ExecuteNonQueryAsync();
                        }

                        using (var insertCmd = new NpgsqlCommand(insertSql, connection, transaction))
                        {
                            insertCmd.CommandTimeout = 120;
                            foreach (var p in insertParameters)
                            {
                                insertCmd.Parameters.Add(p);
                            }
                            await insertCmd.ExecuteNonQueryAsync();
                        }

                        using (var resCmd = new NpgsqlCommand(resumenSql, connection, transaction))
                        {
                            resCmd.CommandTimeout = 120;
                            await NpgsqlDataSetHelper.FillTableAsync(resCmd, dataSet);
                        }

                        using (var detCmd = new NpgsqlCommand(detalleSql, connection, transaction))
                        {
                            detCmd.CommandTimeout = 120;
                            foreach (var p in detalleParameters)
                            {
                                detCmd.Parameters.Add(p);
                            }
                            await NpgsqlDataSetHelper.FillTableAsync(detCmd, dataSet);
                        }

                        await transaction.CommitAsync();
                    }
                }

                _logger.LogInformation(
                    "Reporte ejecutado exitosamente: {ReportName}. ResultSets: {Cantidad}",
                    reportName,
                    dataSet.Tables.Count
                );

                return dataSet;
            }
            catch (NpgsqlException pgEx)
            {
                throw WrapNpgsqlException(reportName, pgEx);
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw WrapUnexpectedException(reportName, ex);
            }
        }

        private InvalidOperationException WrapNpgsqlException(string reportName, NpgsqlException pgEx)
        {
            var referenceId = Guid.NewGuid().ToString();
            _logger.LogError(
                pgEx,
                "Error PostgreSQL al ejecutar {ReportName}. ReferenceId: {ReferenceId}, SqlState: {SqlState}",
                reportName,
                referenceId,
                pgEx.SqlState
            );

            var errorMessage = pgEx.SqlState switch
            {
                "57014" => "La consulta excedió el tiempo de espera. Intente con filtros más específicos.",
                "42P01" => "Una tabla requerida no existe en la base de datos.",
                "23502" => "Uno o más parámetros requeridos no fueron proporcionados.",
                _ => $"Error de base de datos: {pgEx.Message}"
            };

            return new InvalidOperationException($"{errorMessage} (Ref: {referenceId})", pgEx);
        }

        private InvalidOperationException WrapUnexpectedException(string reportName, Exception ex)
        {
            var referenceId = Guid.NewGuid().ToString();
            _logger.LogError(
                ex,
                "Error inesperado al ejecutar {ReportName}. ReferenceId: {ReferenceId}",
                reportName,
                referenceId
            );

            return new InvalidOperationException(
                $"Error inesperado al generar reporte (Ref: {referenceId})",
                ex
            );
        }
    }
}

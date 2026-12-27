using System.Diagnostics;
using Microsoft.Extensions.Logging;
using VicidialSync.Application.Abstracciones;
using VicidialSync.Domain.Cargas;

namespace VicidialSync.Application.Cargas
{
    public sealed class CargaVicidialService(
        IOrigenVicidial origen,
        IDestinoCargas destino,
        IControlCargas control,
        ILogger<CargaVicidialService> logger)
    {
        // Carga manual de un rango, sin tocar la tabla de control.
        public async Task<bool> CargarRangoAsync(DateTime desde, DateTime hasta, int? minutosPorBloque, CancellationToken ct = default)
        {
            var ok = true;

            foreach (var tabla in TablaVicidial.Todas)
            {
                try
                {
                    if (!tabla.PorFecha)
                    {
                        await CargarBloqueAsync(tabla, null, null, ct);
                        continue;
                    }

                    foreach (var (inicio, fin) in RangoFechas.Bloques(desde, hasta, minutosPorBloque ?? tabla.MinutosBloque))
                        await CargarBloqueAsync(tabla, inicio, fin, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Falló la carga de {Tabla}", tabla);
                    ok = false;
                }
            }

            return ok;
        }

        // Carga inicial reanudable: sigue desde FECHA_HASTA_CARGADA y llega hasta hoy 00:00 (hora del servidor VICIdial).
        public async Task<bool> CargaInicialAsync(DateTime fechaInicio, int? minutosPorBloque, CancellationToken ct = default) =>
            (await EjecutarAsync(fechaInicio, minutosPorBloque, nocturna: false, margenDias: 0, ct)).Ok;

        // Corrida de cada noche: si una tabla no tiene la carga inicial completa la hace (o la retoma);
        // si ya la tiene, trae desde FECHA_HASTA_CARGADA menos el margen hasta hoy 00:00 (día vencido).
        public Task<ResumenCorrida> CargaNocturnaAsync(DateTime fechaInicio, int margenDias, int? minutosPorBloque, CancellationToken ct = default) =>
            EjecutarAsync(fechaInicio, minutosPorBloque, nocturna: true, margenDias, ct);

        private async Task<ResumenCorrida> EjecutarAsync(DateTime fechaInicio, int? minutosPorBloque, bool nocturna, int margenDias, CancellationToken ct)
        {
            var idCorrida = Guid.NewGuid();
            var hoyVicidial = await origen.HoyAsync(ct);
            var resultados = new List<ResultadoTabla>();

            logger.LogInformation("Corrida {Tipo} {Corrida}: hasta {Hasta:yyyy-MM-dd HH:mm} (hora VICIdial)",
                nocturna ? TipoCarga.Nocturna : TipoCarga.Inicial, idCorrida, hoyVicidial);

            foreach (var tabla in TablaVicidial.Todas)
            {
                var estado = await control.LeerAsync(tabla, ct);
                var esInicial = !estado.CargaInicialCompleta;

                if (!esInicial && !nocturna)
                {
                    logger.LogInformation("{Tabla}: carga inicial ya completa, se omite.", tabla);
                    continue;
                }

                DateTime? desde = null;
                DateTime? hasta = null;
                if (tabla.PorFecha)
                {
                    desde = esInicial
                        ? estado.FechaHastaCargada ?? fechaInicio
                        : (estado.FechaHastaCargada ?? hoyVicidial).AddDays(-margenDias);
                    hasta = hoyVicidial;
                }

                var tipo = esInicial ? TipoCarga.Inicial : TipoCarga.Nocturna;
                resultados.Add(await CargarTablaAsync(idCorrida, tabla, tipo, desde, hasta, estado.FechaHastaCargada, minutosPorBloque, ct));
            }

            return new ResumenCorrida(hoyVicidial, resultados);
        }

        private async Task<ResultadoTabla> CargarTablaAsync(Guid idCorrida, TablaVicidial tabla, string tipo, DateTime? desde, DateTime? hasta,
            DateTime? marcaActual, int? minutosPorBloque, CancellationToken ct)
        {
            var idBitacora = await control.AbrirBitacoraAsync(idCorrida, tabla, tipo, desde, hasta, ct);
            var totales = ResultadoBloque.Vacio;
            var leidasUltimoDia = 0L;
            var llegoA = desde;

            try
            {
                if (!tabla.PorFecha)
                {
                    totales = await CargarBloqueAsync(tabla, null, null, ct);
                }
                else
                {
                    if (desde < hasta)
                        logger.LogInformation("{Tabla} ({Tipo}): cargando de {Desde:yyyy-MM-dd HH:mm} a {Hasta:yyyy-MM-dd HH:mm}", tabla, tipo, desde, hasta);

                    foreach (var (inicio, fin) in RangoFechas.Bloques(desde!.Value, hasta!.Value, minutosPorBloque ?? tabla.MinutosBloque))
                    {
                        var resultado = await CargarBloqueAsync(tabla, inicio, fin, ct);
                        totales = totales.Sumar(resultado);
                        if (inicio >= hasta.Value.AddDays(-1))
                            leidasUltimoDia += resultado.Leidas;

                        // Bloques vacíos no tocan el destino; el avance solo se guarda si pasa la marca que ya había.
                        if (resultado.Leidas > 0 && (marcaActual is null || fin > marcaActual))
                        {
                            await control.GuardarAsync(tabla, fin, tipo == TipoCarga.Nocturna, false, ct);
                            llegoA = fin;
                        }
                    }
                }

                await control.GuardarAsync(tabla, hasta, true, true, ct);
                await control.CerrarBitacoraAsync(idBitacora, EstadoCarga.Ok, totales, hasta, null, ct);
                logger.LogInformation("{Tabla} ({Tipo}): terminada. Leídas {Leidas}, insertadas {Insertadas}, actualizadas {Actualizadas}",
                    tabla, tipo, totales.Leidas, totales.Insertadas, totales.Actualizadas);
                return new ResultadoTabla(tabla, totales, leidasUltimoDia, null);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "{Tabla} ({Tipo}): falló; avance guardado hasta {LlegoA:yyyy-MM-dd HH:mm}", tabla, tipo, llegoA);
                var mensaje = ex.Message.Length > 4000 ? ex.Message[..4000] : ex.Message;
                await control.CerrarBitacoraAsync(idBitacora, EstadoCarga.Error, totales, llegoA, mensaje, CancellationToken.None);

                if (ex is OperationCanceledException)
                    throw;

                return new ResultadoTabla(tabla, totales, leidasUltimoDia, mensaje);
            }
        }

        private async Task<ResultadoBloque> CargarBloqueAsync(TablaVicidial tabla, DateTime? desde, DateTime? hasta, CancellationToken ct)
        {
            var reloj = Stopwatch.StartNew();

            // Se lee todo el bloque a memoria para soltar rápido el candado de MyISAM.
            using var datos = await origen.LeerAsync(tabla, desde, hasta, ct);
            var segundosLectura = reloj.Elapsed.TotalSeconds;

            if (datos.Rows.Count == 0)
            {
                logger.LogInformation("{Tabla} {Desde:yyyy-MM-dd HH:mm} a {Hasta:yyyy-MM-dd HH:mm}: sin datos (lectura {Lectura:F1}s)",
                    tabla, desde, hasta, segundosLectura);
                return ResultadoBloque.Vacio;
            }

            var resultado = await destino.CargarAsync(tabla, datos, ct);

            logger.LogInformation(
                "{Tabla} {Desde:yyyy-MM-dd HH:mm} a {Hasta:yyyy-MM-dd HH:mm}: leídas {Leidas}, insertadas {Insertadas}, actualizadas {Actualizadas} (lectura {Lectura:F1}s, total {Total:F1}s)",
                tabla, desde, hasta, resultado.Leidas, resultado.Insertadas, resultado.Actualizadas,
                segundosLectura, reloj.Elapsed.TotalSeconds);

            return resultado;
        }
    }
}

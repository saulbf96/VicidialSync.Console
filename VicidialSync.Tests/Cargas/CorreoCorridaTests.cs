using System.Data;
using Microsoft.Extensions.Logging.Abstractions;
using VicidialSync.Application.Abstracciones;
using VicidialSync.Application.Cargas;
using VicidialSync.Domain.Cargas;

namespace VicidialSync.Tests.Cargas
{
    public class CorreoCorridaTests
    {
        private static readonly DateTime Hoy = new(2026, 12, 28);

        [Fact]
        public async Task Corrida_buena_manda_un_correo_ok_con_el_dia_cargado()
        {
            var (servicio, _, avisos) = Crear();

            Assert.True(await servicio.EjecutarAsync(Hoy.AddDays(-3), 2, null));

            var (asunto, cuerpo) = Assert.Single(avisos.Enviados);
            Assert.Equal("Carga nocturna OK - 27/12/2026", asunto);
            // vicidial_log: 48 bloques de 30 min x 10 filas = solo el último día, no los tres.
            Assert.Contains("Registros del 27/12/2026: 480", cuerpo);
            Assert.DoesNotContain("AVISO", cuerpo);
        }

        [Fact]
        public async Task Dia_sin_llamadas_avisa_aunque_los_dias_releidos_si_tengan()
        {
            var (servicio, origen, avisos) = Crear();
            origen.VacioDesde = Hoy.AddDays(-1);

            Assert.True(await servicio.EjecutarAsync(Hoy.AddDays(-3), 2, null));

            var (asunto, cuerpo) = Assert.Single(avisos.Enviados);
            Assert.Equal("Carga nocturna OK, sin llamadas - 27/12/2026", asunto);
            Assert.Contains("AVISO", cuerpo);
        }

        [Fact]
        public async Task Si_falla_una_tabla_el_correo_dice_cual_y_por_que()
        {
            var (servicio, origen, avisos) = Crear();
            origen.FallaEn = TablaVicidial.CarrierLog;

            Assert.False(await servicio.EjecutarAsync(Hoy.AddDays(-3), 2, null));

            var (asunto, cuerpo) = Assert.Single(avisos.Enviados);
            Assert.Equal("Carga nocturna ERROR - 27/12/2026", asunto);
            Assert.Contains("vicidial_carrier_log: ERROR", cuerpo);
            Assert.Contains("Error: Falla simulada", cuerpo);
            Assert.Contains("vicidial_log: OK", cuerpo);
        }

        [Fact]
        public async Task Si_no_hay_conexion_manda_error_y_la_corrida_falla()
        {
            var (servicio, origen, avisos) = Crear();
            origen.SinConexion = true;

            await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.EjecutarAsync(Hoy.AddDays(-3), 2, null));

            var (asunto, cuerpo) = Assert.Single(avisos.Enviados);
            Assert.Contains("ERROR", asunto);
            Assert.Contains("Sin conexión", cuerpo);
        }

        private static (CorridaNocturnaService, Origen, Avisos) Crear()
        {
            var origen = new Origen();
            var avisos = new Avisos();
            var cargas = new CargaVicidialService(origen, new Destino(), new Control(), NullLogger<CargaVicidialService>.Instance);
            return (new CorridaNocturnaService(cargas, avisos), origen, avisos);
        }

        private sealed class Avisos : INotificador
        {
            public List<(string Asunto, string Cuerpo)> Enviados { get; } = [];

            public Task EnviarAsync(string asunto, string cuerpo, CancellationToken ct)
            {
                Enviados.Add((asunto, cuerpo));
                return Task.CompletedTask;
            }
        }

        private sealed class Origen : IOrigenVicidial
        {
            public DateTime? VacioDesde { get; set; }
            public TablaVicidial? FallaEn { get; set; }
            public bool SinConexion { get; set; }

            public Task<DateTime> HoyAsync(CancellationToken ct) =>
                SinConexion ? throw new InvalidOperationException("Sin conexión") : Task.FromResult(Hoy);

            public Task<DataTable> LeerAsync(TablaVicidial tabla, DateTime? desde, DateTime? hasta, CancellationToken ct)
            {
                if (tabla == FallaEn)
                    throw new InvalidOperationException("Falla simulada");

                var datos = new DataTable();
                datos.Columns.Add("x", typeof(int));
                if (desde is null || VacioDesde is null || desde < VacioDesde)
                    datos.Rows.Add(1);
                return Task.FromResult(datos);
            }
        }

        private sealed class Destino : IDestinoCargas
        {
            public Task<ResultadoBloque> CargarAsync(TablaVicidial tabla, DataTable datos, CancellationToken ct) =>
                Task.FromResult(new ResultadoBloque(10, 10, 0));
        }

        private sealed class Control : IControlCargas
        {
            public Task<EstadoControl> LeerAsync(TablaVicidial tabla, CancellationToken ct) =>
                Task.FromResult(new EstadoControl(true, Hoy.AddDays(-1)));

            public Task GuardarAsync(TablaVicidial tabla, DateTime? fechaHastaCargada, bool cargaInicialCompleta, bool corridaOk, CancellationToken ct) =>
                Task.CompletedTask;

            public Task<long> AbrirBitacoraAsync(Guid idCorrida, TablaVicidial tabla, string tipoCarga, DateTime? desde, DateTime? hasta, CancellationToken ct) =>
                Task.FromResult(1L);

            public Task CerrarBitacoraAsync(long idBitacora, string estado, ResultadoBloque totales, DateTime? hasta, string? mensaje, CancellationToken ct) =>
                Task.CompletedTask;
        }
    }
}

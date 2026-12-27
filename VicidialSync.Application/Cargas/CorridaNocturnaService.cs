using System.Diagnostics;
using VicidialSync.Application.Abstracciones;

namespace VicidialSync.Application.Cargas
{
    // Hace la carga nocturna y avisa por correo cómo terminó, también si truena a la mitad.
    public sealed class CorridaNocturnaService(CargaVicidialService cargas, INotificador notificador)
    {
        public async Task<bool> EjecutarAsync(DateTime fechaInicio, int margenDias, int? minutosPorBloque, CancellationToken ct = default)
        {
            var reloj = Stopwatch.StartNew();

            try
            {
                var resumen = await cargas.CargaNocturnaAsync(fechaInicio, margenDias, minutosPorBloque, ct);
                var (asunto, cuerpo) = CorreoCorrida.DeResumen(resumen, reloj.Elapsed, Environment.MachineName);
                await notificador.EnviarAsync(asunto, cuerpo, ct);
                return resumen.Ok;
            }
            catch (Exception ex)
            {
                var (asunto, cuerpo) = CorreoCorrida.DeFalla(ex, reloj.Elapsed, Environment.MachineName);
                await notificador.EnviarAsync(asunto, cuerpo, CancellationToken.None);
                throw;
            }
        }
    }
}

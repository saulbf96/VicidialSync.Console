using System.Globalization;
using System.Text;
using VicidialSync.Domain.Cargas;

namespace VicidialSync.Application.Cargas
{
    public static class CorreoCorrida
    {
        private static readonly CultureInfo Formato = CultureInfo.InvariantCulture;

        public static (string Asunto, string Cuerpo) DeResumen(ResumenCorrida resumen, TimeSpan duracion, string servidor)
        {
            var dia = resumen.Hasta.AddDays(-1).ToString("dd/MM/yyyy", Formato);
            var log = resumen.Tablas.FirstOrDefault(t => t.Tabla == TablaVicidial.Log);
            var sinLlamadas = log is { Ok: true, LeidasUltimoDia: 0 };

            var asunto = !resumen.Ok ? $"Carga nocturna ERROR - {dia}"
                : sinLlamadas ? $"Carga nocturna OK, sin llamadas - {dia}"
                : $"Carga nocturna OK - {dia}";

            var texto = new StringBuilder();
            texto.AppendLine(resumen.Ok ? "La carga nocturna de VICIDIAL terminó bien." : "La carga nocturna de VICIDIAL terminó CON ERRORES.");
            texto.AppendLine();
            texto.AppendLine($"Día cargado: {dia}");
            texto.AppendLine($"Servidor: {servidor}");
            texto.AppendLine($"Duración: {Duracion(duracion)}");
            if (sinLlamadas)
            {
                texto.AppendLine();
                texto.AppendLine($"AVISO: VICIdial no tiene llamadas del {dia}. Si ese día sí se marcó, hay que preguntar al proveedor.");
            }

            foreach (var tabla in resumen.Tablas)
            {
                texto.AppendLine();
                texto.AppendLine($"{tabla.Tabla}: {(tabla.Ok ? "OK" : "ERROR")}");
                if (tabla.Tabla.PorFecha)
                    texto.AppendLine($"  Registros del {dia}: {Numero(tabla.LeidasUltimoDia)}");
                texto.AppendLine($"  Nuevas: {Numero(tabla.Totales.Insertadas)}");
                texto.AppendLine($"  Actualizadas: {Numero(tabla.Totales.Actualizadas)}");
                if (!tabla.Ok)
                    texto.AppendLine($"  Error: {tabla.Error}");
            }

            if (!resumen.Ok)
            {
                texto.AppendLine();
                texto.AppendLine("La siguiente corrida retoma desde donde se quedó. El detalle está en el log del servidor.");
            }

            return (asunto, texto.ToString());
        }

        public static (string Asunto, string Cuerpo) DeFalla(Exception error, TimeSpan duracion, string servidor) =>
            ("Carga nocturna ERROR - no se pudo completar",
             $"""
             La carga nocturna de VICIDIAL se detuvo antes de terminar.

             Servidor: {servidor}
             Duración: {Duracion(duracion)}
             Error: {error.Message}

             La siguiente corrida retoma desde donde se quedó. El detalle está en el log del servidor.
             """);

        private static string Numero(long valor) => valor.ToString("N0", Formato);

        private static string Duracion(TimeSpan duracion) => $"{(int)duracion.TotalMinutes} min {duracion.Seconds} s";
    }
}

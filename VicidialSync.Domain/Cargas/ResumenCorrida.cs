namespace VicidialSync.Domain.Cargas
{
    // LeidasUltimoDia: solo lo del día que se está cargando, sin contar los días de relectura.
    public sealed record ResultadoTabla(TablaVicidial Tabla, ResultadoBloque Totales, long LeidasUltimoDia, string? Error)
    {
        public bool Ok => Error is null;
    }

    public sealed record ResumenCorrida(DateTime Hasta, IReadOnlyList<ResultadoTabla> Tablas)
    {
        public bool Ok => Tablas.All(t => t.Ok);
    }
}

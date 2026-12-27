namespace VicidialSync.Application.Abstracciones
{
    public interface INotificador
    {
        // No lanza: si el envío falla solo queda en el log.
        Task EnviarAsync(string asunto, string cuerpo, CancellationToken ct);
    }
}

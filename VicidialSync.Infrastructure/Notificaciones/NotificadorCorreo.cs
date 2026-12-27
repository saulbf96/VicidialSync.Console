using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using VicidialSync.Application.Abstracciones;

namespace VicidialSync.Infrastructure.Notificaciones
{
    public sealed class CorreoOptions
    {
        public const string Seccion = "Correo";

        public bool Habilitado { get; init; }
        public string Servidor { get; init; } = "";
        public int Puerto { get; init; } = 587;
        public string Seguridad { get; init; } = "StartTls";
        public string Usuario { get; init; } = "";
        public string Contrasena { get; init; } = "";
        public string De { get; init; } = "";
        public string[] Para { get; init; } = [];
    }

    public sealed class NotificadorCorreo(IOptions<CorreoOptions> opciones, ILogger<NotificadorCorreo> logger) : INotificador
    {
        public async Task EnviarAsync(string asunto, string cuerpo, CancellationToken ct)
        {
            try
            {
                var correo = opciones.Value;
                if (!correo.Habilitado)
                {
                    logger.LogInformation("Correo deshabilitado, no se envía: {Asunto}", asunto);
                    return;
                }

                using var mensaje = new MimeMessage();
                mensaje.From.Add(MailboxAddress.Parse(correo.De));
                foreach (var para in correo.Para)
                    mensaje.To.Add(MailboxAddress.Parse(para));
                mensaje.Subject = $"[VICIDIAL] {asunto}";
                mensaje.Body = new TextPart("plain") { Text = cuerpo };

                using var smtp = new SmtpClient { Timeout = 30_000 };
                var seguridad = correo.Seguridad switch
                {
                    "SslOnConnect" => SecureSocketOptions.SslOnConnect,
                    "Ninguna" => SecureSocketOptions.None,
                    _ => SecureSocketOptions.StartTls,
                };
                await smtp.ConnectAsync(correo.Servidor, correo.Puerto, seguridad, ct);
                if (!string.IsNullOrEmpty(correo.Usuario))
                    await smtp.AuthenticateAsync(correo.Usuario, correo.Contrasena, ct);
                await smtp.SendAsync(new SmtpSendRequest(mensaje), ct);
                logger.LogInformation("Correo enviado: {Asunto}", asunto);
                await smtp.DisconnectAsync(true, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "No se pudo enviar el correo: {Asunto}", asunto);
            }
        }
    }
}

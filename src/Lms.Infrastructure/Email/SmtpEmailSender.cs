using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Email;

/// <summary>
/// Gửi email qua SMTP (Gmail, Office 365, hoặc Mailpit khi phát triển). Cấu hình mục "Email" trong appsettings / biến môi trường.
/// Để trống Email:Host thì không gửi (chỉ có thông báo trong ứng dụng).
/// </summary>
public sealed class SmtpEmailSender(IConfiguration config, ILogger<SmtpEmailSender> logger) : SharedKernel.Abstractions.IEmailSender
{
    private readonly string? _host = config["Email:Host"];
    private readonly int _port = int.TryParse(config["Email:Port"], out var p) ? p : 587;
    private readonly string? _user = config["Email:User"];
    private readonly string? _password = config["Email:Password"];
    private readonly string _from = config["Email:From"] is { Length: > 0 } f ? f : config["Email:User"] ?? "no-reply@lms.local";
    private readonly string _fromName = config["Email:FromName"] ?? "Hệ thống đào tạo";
    private readonly bool _ssl = !string.Equals(config["Email:EnableSsl"], "false", StringComparison.OrdinalIgnoreCase);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_host);

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default, SharedKernel.Abstractions.EmailAttachment? attachment = null)
    {
        if (!IsConfigured) return;
        using var client = new SmtpClient(_host, _port) { EnableSsl = _ssl, DeliveryMethod = SmtpDeliveryMethod.Network };
        if (!string.IsNullOrEmpty(_user)) client.Credentials = new NetworkCredential(_user, _password);
        using var msg = new MailMessage(new MailAddress(_from, _fromName), new MailAddress(to))
        {
            Subject = subject, Body = htmlBody, IsBodyHtml = true,
            SubjectEncoding = System.Text.Encoding.UTF8, BodyEncoding = System.Text.Encoding.UTF8,
        };
        // MailMessage.Dispose giải phóng luôn file đính kèm và stream bên dưới
        if (attachment is not null) msg.Attachments.Add(new Attachment(new MemoryStream(attachment.Content), attachment.FileName, attachment.ContentType));
        await client.SendMailAsync(msg, ct);
        logger.LogInformation("Đã gửi email \"{Subject}\" tới {To}", subject, to);
    }
}

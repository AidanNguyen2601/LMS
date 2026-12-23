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
    /// <summary>Thời gian chờ tối đa mỗi email (mặc định của SmtpClient là 100 giây, quá lâu cho job nền).</summary>
    private readonly int _timeoutMs = int.TryParse(config["Email:TimeoutSeconds"], out var t) && t > 0 ? t * 1000 : 15000;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_host);

    /// <summary>Ngắt tạm khi máy chủ email không kết nối được (dùng chung vì sender là singleton).</summary>
    internal SendCircuit Circuit { get; } = new();

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default, SharedKernel.Abstractions.EmailAttachment? attachment = null)
    {
        if (!IsConfigured) return;
        if (Circuit.IsOpen(DateTime.UtcNow))
            throw new SmtpException($"Tạm ngừng gửi email tới {Circuit.OpenUntil:HH:mm:ss} UTC vì máy chủ email {_host} không kết nối được");
        using var client = new SmtpClient(_host, _port) { EnableSsl = _ssl, DeliveryMethod = SmtpDeliveryMethod.Network, Timeout = _timeoutMs };
        if (!string.IsNullOrEmpty(_user)) client.Credentials = new NetworkCredential(_user, _password);
        using var msg = new MailMessage(new MailAddress(_from, _fromName), new MailAddress(to))
        {
            Subject = subject, Body = htmlBody, IsBodyHtml = true,
            SubjectEncoding = System.Text.Encoding.UTF8, BodyEncoding = System.Text.Encoding.UTF8,
        };
        // MailMessage.Dispose giải phóng luôn file đính kèm và stream bên dưới
        if (attachment is not null) msg.Attachments.Add(new Attachment(new MemoryStream(attachment.Content), attachment.FileName, attachment.ContentType));
        try
        {
            await client.SendMailAsync(msg, ct);
            Circuit.Success();
        }
        catch (Exception ex) when (IsConnectionFailure(ex))
        {
            if (Circuit.Failure(DateTime.UtcNow))
                logger.LogError("Máy chủ email {Host}:{Port} không kết nối được, tạm ngừng gửi email trong {Minutes} phút", _host, _port, Circuit.OpenFor.TotalMinutes);
            throw;
        }
        logger.LogInformation("Đã gửi email \"{Subject}\" tới {To}", subject, to);
    }

    /// <summary>Lỗi do không kết nối được máy chủ (DNS, từ chối kết nối, hết thời gian) — không phải lỗi địa chỉ người nhận.</summary>
    public static bool IsConnectionFailure(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is System.Net.Sockets.SocketException or TimeoutException or IOException) return true;
        return false;
    }
}

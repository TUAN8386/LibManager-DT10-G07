// ============================================================
// Người thực hiện: Nguyễn Mạnh Tùng – MSSV 2410900086
// Công việc: W6-02/W6-04 – email nhắc hạn, quản trị người dùng (tuần 6, nhánh feature/tung-email-admin)
// Đề tài DT10 LibManager – Nhóm 07 – K24CNT1
// ============================================================

using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace LibManager.Web.Services;

public interface IAppEmailSender
{
    Task SendAsync(string toAddress, string toName, string subject, string htmlBody, CancellationToken ct = default);
}

/// <summary>
/// Gửi email qua SMTP bằng MailKit. Nếu chưa cấu hình Smtp:Host thì chỉ ghi log
/// (tiện khi phát triển; có thể dùng smtp4dev/Mailtrap để xem thư thật).
/// </summary>
public class SmtpEmailSender : IAppEmailSender
{
    private readonly SmtpOptions _opt;
    private readonly ILogger<SmtpEmailSender> _log;

    public SmtpEmailSender(IOptions<SmtpOptions> opt, ILogger<SmtpEmailSender> log)
    {
        _opt = opt.Value;
        _log = log;
    }

    public async Task SendAsync(string toAddress, string toName, string subject, string htmlBody, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toAddress)) return;
        if (string.IsNullOrWhiteSpace(_opt.Host))
        {
            _log.LogInformation("[Email giả lập] Tới: {To} | Tiêu đề: {Subject}", toAddress, subject);
            return;
        }

        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(_opt.FromName, _opt.FromAddress));
        msg.To.Add(new MailboxAddress(toName, toAddress));
        msg.Subject = subject;
        msg.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        try
        {
            using var client = new SmtpClient();
            var secure = _opt.UseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable;
            await client.ConnectAsync(_opt.Host, _opt.Port, secure, ct);
            if (!string.IsNullOrEmpty(_opt.User))
                await client.AuthenticateAsync(_opt.User, _opt.Password ?? string.Empty, ct);
            await client.SendAsync(msg, ct);
            await client.DisconnectAsync(true, ct);
        }
        catch (Exception ex)
        {
            // Không để lỗi email làm hỏng nghiệp vụ chính.
            _log.LogWarning(ex, "Gửi email tới {To} thất bại", toAddress);
        }
    }
}

/// <summary>Mẫu nội dung email.</summary>
public static class EmailTemplates
{
    private static string Wrap(string body) =>
        $"<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#1f2937\">{body}" +
        "<p style=\"color:#6b7280;font-size:12px;margin-top:24px\">Thư viện LibManager – email tự động, vui lòng không trả lời.</p></div>";

    public static string CheckoutConfirm(string name, string loanCode, IEnumerable<(string Title, DateTime Due)> items)
    {
        var rows = string.Join("", items.Select(i =>
            $"<tr><td style=\"padding:4px 8px;border:1px solid #ddd\">{System.Net.WebUtility.HtmlEncode(i.Title)}</td><td style=\"padding:4px 8px;border:1px solid #ddd\">{i.Due:dd/MM/yyyy}</td></tr>"));
        return Wrap($"<p>Chào {System.Net.WebUtility.HtmlEncode(name)},</p><p>Bạn vừa mượn sách theo phiếu <b>{loanCode}</b>:</p>" +
                    $"<table style=\"border-collapse:collapse\"><tr><th style=\"padding:4px 8px;border:1px solid #ddd\">Nhan đề</th><th style=\"padding:4px 8px;border:1px solid #ddd\">Hạn trả</th></tr>{rows}</table>");
    }

    public static string DueReminder(string name, string title, DateTime due) =>
        Wrap($"<p>Chào {System.Net.WebUtility.HtmlEncode(name)},</p><p>Sách <b>{System.Net.WebUtility.HtmlEncode(title)}</b> sẽ đến hạn trả vào <b>{due:dd/MM/yyyy}</b>. Bạn có thể gia hạn trực tuyến tại mục “Sách của tôi”.</p>");

    public static string OverdueReminder(string name, string title, DateTime due, int days, decimal fine) =>
        Wrap($"<p>Chào {System.Net.WebUtility.HtmlEncode(name)},</p><p>Sách <b>{System.Net.WebUtility.HtmlEncode(title)}</b> đã quá hạn trả <b>{days} ngày</b> (hạn {due:dd/MM/yyyy}). Phí quá hạn tạm tính: <b>{fine.FormatVnd()}</b>. Vui lòng trả sách sớm.</p>");

    public static string HoldReady(string name, string title, DateTime expires) =>
        Wrap($"<p>Chào {System.Net.WebUtility.HtmlEncode(name)},</p><p>Sách bạn đặt giữ <b>{System.Net.WebUtility.HtmlEncode(title)}</b> đã sẵn sàng. Thư viện giữ sách cho bạn đến hết ngày <b>{expires:dd/MM/yyyy}</b>.</p>");

    public static string Welcome(string name, string cardNumber) =>
        Wrap($"<p>Chào {System.Net.WebUtility.HtmlEncode(name)},</p><p>Bạn đã đăng ký tài khoản thư viện thành công. Mã thẻ của bạn: <b>{cardNumber}</b>.</p>" +
             "<p>Thẻ đang <b>chờ xác minh</b>. Vui lòng mang CCCD hoặc thẻ sinh viên/cán bộ đến quầy thủ thư để nhận thẻ và mở khóa quyền mượn, đặt giữ sách.</p>");

    public static string ResetPassword(string name, string link) =>
        Wrap($"<p>Chào {System.Net.WebUtility.HtmlEncode(name)},</p><p>Nhấn vào liên kết sau để đặt lại mật khẩu: <a href=\"{link}\">Đặt lại mật khẩu</a>. Liên kết có hiệu lực trong thời gian ngắn.</p>");
}

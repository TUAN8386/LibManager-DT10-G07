// ============================================================
// Người thực hiện: Nguyễn Mạnh Tùng – MSSV 2410900086
// Công việc: W6-02/W6-04 – email nhắc hạn, quản trị người dùng (tuần 6, nhánh feature/tung-email-admin)
// Đề tài DT10 LibManager – Nhóm 07 – K24CNT1
// ============================================================

using LibManager.Web.Data;
using LibManager.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LibManager.Web.Services;

/// <summary>
/// Tác vụ nền chạy định kỳ:
///  1) Email nhắc trước hạn trả N ngày; 2) email nhắc quá hạn (tối đa 1 lần/ngày);
///  3) hủy lượt giữ sách quá hạn nhận và chuyển cho người kế tiếp (BR-07).
/// </summary>
public class ReminderBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly LibraryOptions _opt;
    private readonly ILogger<ReminderBackgroundService> _log;

    public ReminderBackgroundService(IServiceScopeFactory scopes, IOptions<LibraryOptions> opt, ILogger<ReminderBackgroundService> log)
    {
        _scopes = scopes;
        _opt = opt.Value;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Chờ ứng dụng khởi động xong (migration/seed) rồi mới chạy.
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); } catch (TaskCanceledException) { return; }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, _opt.BackgroundIntervalMinutes)));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "Tác vụ nhắc hạn gặp lỗi");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LibraryDbContext>();
        var email = scope.ServiceProvider.GetRequiredService<IAppEmailSender>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        var reservations = scope.ServiceProvider.GetRequiredService<IReservationService>();
        var now = time.GetLocalNow().DateTime;
        var today = now.Date;

        var expired = await reservations.ExpireHoldsAsync(ct);
        if (expired > 0) _log.LogInformation("Đã hủy {Count} lượt giữ sách quá hạn nhận", expired);

        var dueLimit = today.AddDays(_opt.ReminderDaysBefore + 1);
        var items = await db.LoanItems
            .Include(li => li.Copy!).ThenInclude(c => c.Book)
            .Include(li => li.Loan!).ThenInclude(l => l.Reader!).ThenInclude(r => r.ReaderType)
            .Where(li => li.Status == LoanItemStatus.Borrowing
                         && li.DueDate < dueLimit
                         && li.Loan!.Reader!.Email != null
                         && (li.RemindedAt == null || li.RemindedAt < today))
            .ToListAsync(ct);

        int sent = 0;
        foreach (var li in items)
        {
            var reader = li.Loan!.Reader!;
            var title = li.Copy!.Book!.Title;
            if (li.DueDate >= now)
            {
                // Chỉ nhắc trước hạn một lần.
                if (li.RemindedAt != null) continue;
                await email.SendAsync(reader.Email!, reader.FullName, "[Thư viện] Sắp đến hạn trả sách",
                    EmailTemplates.DueReminder(reader.FullName, title, li.DueDate), ct);
            }
            else
            {
                var days = FineCalculator.OverdueDays(li.DueDate, now);
                var fine = FineCalculator.OverdueFine(days, reader.ReaderType!.FinePerDay, li.Copy.Book.Price);
                await email.SendAsync(reader.Email!, reader.FullName, "[Thư viện] Sách đã quá hạn trả",
                    EmailTemplates.OverdueReminder(reader.FullName, title, li.DueDate, days, fine), ct);
            }
            li.RemindedAt = now;
            sent++;
        }
        await db.SaveChangesAsync(ct);
        if (sent > 0) _log.LogInformation("Đã gửi {Count} email nhắc hạn", sent);
    }
}

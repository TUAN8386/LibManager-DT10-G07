// ============================================================
// Người thực hiện: Đinh Anh Tuấn – MSSV 2410900083
// Công việc: W6-01 – gia hạn, đặt giữ FIFO, hết hạn giữ (tuần 6, nhánh feature/tuan-dat-giu)
// Đề tài DT10 LibManager – Nhóm 07 – K24CNT1
// ============================================================

using LibManager.Web.Data;
using LibManager.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LibManager.Web.Services;

public interface IReservationService
{
    /// <summary>Độc giả đặt giữ một đầu sách. Trả về vị trí trong hàng đợi.</summary>
    Task<ServiceResult<int>> ReserveAsync(int readerId, int bookId);
    Task<ServiceResult> CancelAsync(int reservationId, int? onlyForReaderId);
    /// <summary>
    /// Giao bản sao vừa rảnh cho người đầu hàng đợi (BR-07). Không gọi SaveChanges.
    /// Trả về yêu cầu đặt giữ được kích hoạt, hoặc null nếu không ai chờ (bản sao về Sẵn sàng).
    /// </summary>
    Task<Reservation?> AssignCopyToNextAsync(BookCopy copy, DateTime now);
    /// <summary>Hủy các lượt giữ sách quá hạn nhận và chuyển cho người kế tiếp.</summary>
    Task<int> ExpireHoldsAsync(CancellationToken ct = default);
}

public class ReservationService : IReservationService
{
    private readonly LibraryDbContext _db;
    private readonly LibraryOptions _opt;
    private readonly TimeProvider _time;
    private readonly IAppEmailSender _email;

    public ReservationService(LibraryDbContext db, IOptions<LibraryOptions> opt, TimeProvider time, IAppEmailSender email)
    {
        _db = db;
        _opt = opt.Value;
        _time = time;
        _email = email;
    }

    private DateTime Now => _time.GetLocalNow().DateTime;

    public async Task<ServiceResult<int>> ReserveAsync(int readerId, int bookId)
    {
        var now = Now;
        var reader = await _db.Readers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == readerId);
        if (reader is null) return ServiceResult<int>.Fail("READER_NOT_FOUND", "Không tìm thấy độc giả.");
        if (reader.IsLocked) return ServiceResult<int>.Fail("CARD_LOCKED", "Thẻ thư viện đang bị khóa.");
        if (reader.ExpiredAt.Date < now.Date) return ServiceResult<int>.Fail("CARD_EXPIRED", "Thẻ thư viện đã hết hạn.");

        var book = await _db.Books.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bookId);
        if (book is null) return ServiceResult<int>.Fail("BOOK_NOT_FOUND", "Không tìm thấy đầu sách.");
        if (book.IsReferenceOnly) return ServiceResult<int>.Fail("REFERENCE_ONLY", "Sách chỉ đọc tại chỗ, không nhận đặt giữ.");

        var copies = await _db.BookCopies.AsNoTracking().Where(c => c.BookId == bookId).Select(c => c.Status).ToListAsync();
        if (!copies.Any(s => s is CopyStatus.Available or CopyStatus.OnLoan or CopyStatus.OnHold))
            return ServiceResult<int>.Fail("NO_COPY", "Đầu sách hiện không có bản sao lưu hành.");
        if (copies.Any(s => s == CopyStatus.Available))
            return ServiceResult<int>.Fail("AVAILABLE", "Đầu sách đang có bản sao trên kệ, bạn có thể đến thư viện mượn trực tiếp.");

        bool dup = await _db.Reservations.AnyAsync(r => r.ReaderId == readerId && r.BookId == bookId
                        && (r.Status == ReservationStatus.Waiting || r.Status == ReservationStatus.Ready));
        if (dup) return ServiceResult<int>.Fail("DUPLICATE", "Bạn đã đặt giữ đầu sách này.");

        bool borrowing = await _db.LoanItems.AnyAsync(li => li.Loan!.ReaderId == readerId
                        && li.Status == LoanItemStatus.Borrowing && li.Copy!.BookId == bookId);
        if (borrowing) return ServiceResult<int>.Fail("ALREADY_BORROWING", "Bạn đang mượn một bản sao của đầu sách này.");

        _db.Reservations.Add(new Reservation { BookId = bookId, ReaderId = readerId, CreatedAt = now });
        await _db.SaveChangesAsync();

        int position = await _db.Reservations.CountAsync(r => r.BookId == bookId && r.Status == ReservationStatus.Waiting);
        return ServiceResult<int>.Ok(position, $"Đặt giữ thành công. Bạn đang ở vị trí {position} trong hàng đợi.");
    }

    public async Task<ServiceResult> CancelAsync(int reservationId, int? onlyForReaderId)
    {
        var r = await _db.Reservations.Include(x => x.Copy).FirstOrDefaultAsync(x => x.Id == reservationId);
        if (r is null) return ServiceResult.Fail("NOT_FOUND", "Không tìm thấy yêu cầu đặt giữ.");
        if (onlyForReaderId.HasValue && r.ReaderId != onlyForReaderId) return ServiceResult.Fail("FORBIDDEN", "Bạn không có quyền với yêu cầu này.");
        if (r.Status is not (ReservationStatus.Waiting or ReservationStatus.Ready))
            return ServiceResult.Fail("INVALID_STATE", "Yêu cầu đã kết thúc, không thể hủy.");

        var wasReady = r.Status == ReservationStatus.Ready;
        r.Status = ReservationStatus.Cancelled;
        Reservation? next = null;
        if (wasReady && r.Copy is not null)
        {
            r.Copy.Status = CopyStatus.Available;
            next = await AssignCopyToNextAsync(r.Copy, Now);
        }
        await _db.SaveChangesAsync();
        if (next is not null) await NotifyReadyAsync(next);
        return ServiceResult.Ok("Đã hủy đặt giữ.");
    }

    public async Task<Reservation?> AssignCopyToNextAsync(BookCopy copy, DateTime now)
    {
        var next = await _db.Reservations
            .Include(r => r.Reader)
            .Include(r => r.Book)
            .Where(r => r.BookId == copy.BookId && r.Status == ReservationStatus.Waiting)
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .FirstOrDefaultAsync();

        if (next is null)
        {
            copy.Status = CopyStatus.Available;
            return null;
        }

        next.Status = ReservationStatus.Ready;
        next.ReadyAt = now;
        next.ExpiresAt = now.Date.AddDays(_opt.HoldDays + 1).AddTicks(-1); // giữ hết ngày thứ HoldDays
        next.CopyId = copy.Id;
        copy.Status = CopyStatus.OnHold;
        return next;
    }

    public async Task<int> ExpireHoldsAsync(CancellationToken ct = default)
    {
        var now = Now;
        var expired = await _db.Reservations.Include(r => r.Copy)
            .Where(r => r.Status == ReservationStatus.Ready && r.ExpiresAt < now)
            .ToListAsync(ct);

        var activated = new List<Reservation>();
        foreach (var r in expired)
        {
            r.Status = ReservationStatus.Expired;
            if (r.Copy is not null && r.Copy.Status == CopyStatus.OnHold)
            {
                await _db.SaveChangesAsync(ct); // để truy vấn hàng đợi kế tiếp không lấy lại chính r
                var next = await AssignCopyToNextAsync(r.Copy, now);
                if (next is not null) activated.Add(next);
            }
        }
        await _db.SaveChangesAsync(ct);
        foreach (var n in activated) await NotifyReadyAsync(n);
        return expired.Count;
    }

    private Task NotifyReadyAsync(Reservation r)
    {
        if (r.Reader?.Email is null || r.Book is null || r.ExpiresAt is null) return Task.CompletedTask;
        return _email.SendAsync(r.Reader.Email, r.Reader.FullName, "[Thư viện] Sách đặt giữ đã sẵn sàng",
            EmailTemplates.HoldReady(r.Reader.FullName, r.Book.Title, r.ExpiresAt.Value));
    }
}

// ============================================================
// Người thực hiện: Lê Huy Hoàng – MSSV 2410900038
// Công việc: W6-03 – ReportService và xuất Excel (tuần 6, nhánh feature/hoang-excel)
// Đề tài DT10 LibManager – Nhóm 07 – K24CNT1
// ============================================================

using ClosedXML.Excel;
using LibManager.Web.Data;
using LibManager.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace LibManager.Web.Services;

public interface IReportService
{
    Task<DashboardSummaryDto> GetSummaryAsync();
    /// <summary>Lượt mượn/trả theo ngày (groupBy = "day") hoặc theo tháng ("month").</summary>
    Task<List<LoanStatPoint>> GetLoanStatsAsync(DateTime from, DateTime to, string groupBy);
    Task<List<TopBookDto>> GetTopBooksAsync(DateTime from, DateTime to, int take = 10);
    Task<List<OverdueDto>> GetOverdueAsync(string? search = null);
    Task<List<(string Category, int Loans)>> GetCategoryStatsAsync(DateTime from, DateTime to);
    Task<byte[]> ExportExcelAsync(DateTime from, DateTime to);
}

public class ReportService : IReportService
{
    private readonly LibraryDbContext _db;
    private readonly TimeProvider _time;

    public ReportService(LibraryDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    private DateTime Now => _time.GetLocalNow().DateTime;

    public async Task<DashboardSummaryDto> GetSummaryAsync()
    {
        var now = Now;
        var today = now.Date;
        var tomorrow = today.AddDays(1);
        return new DashboardSummaryDto(
            TotalBooks: await _db.Books.CountAsync(),
            TotalCopies: await _db.BookCopies.CountAsync(c => c.Status != CopyStatus.Withdrawn),
            OnLoan: await _db.LoanItems.CountAsync(li => li.Status == LoanItemStatus.Borrowing),
            Overdue: await _db.LoanItems.CountAsync(li => li.Status == LoanItemStatus.Borrowing && li.DueDate < now),
            Readers: await _db.Readers.CountAsync(),
            UnpaidFines: await _db.Fines.Where(f => !f.IsPaid).SumAsync(f => f.Amount),
            LoansToday: await _db.LoanItems.CountAsync(li => li.Loan!.LoanDate >= today && li.Loan.LoanDate < tomorrow),
            ReturnsToday: await _db.LoanItems.CountAsync(li => li.ReturnedAt >= today && li.ReturnedAt < tomorrow));
    }

    public async Task<List<LoanStatPoint>> GetLoanStatsAsync(DateTime from, DateTime to, string groupBy)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        bool byMonth = string.Equals(groupBy, "month", StringComparison.OrdinalIgnoreCase);

        var loans = await _db.LoanItems.AsNoTracking()
            .Where(li => li.Loan!.LoanDate >= start && li.Loan.LoanDate < end)
            .GroupBy(li => li.Loan!.LoanDate.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToListAsync();
        var returns = await _db.LoanItems.AsNoTracking()
            .Where(li => li.ReturnedAt >= start && li.ReturnedAt < end)
            .GroupBy(li => li.ReturnedAt!.Value.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToListAsync();

        var points = new List<LoanStatPoint>();
        if (byMonth)
        {
            for (var m = new DateTime(start.Year, start.Month, 1); m < end; m = m.AddMonths(1))
            {
                var mEnd = m.AddMonths(1);
                points.Add(new LoanStatPoint(m.ToString("MM/yyyy"),
                    loans.Where(x => x.Day >= m && x.Day < mEnd).Sum(x => x.Count),
                    returns.Where(x => x.Day >= m && x.Day < mEnd).Sum(x => x.Count)));
            }
        }
        else
        {
            for (var d = start; d < end; d = d.AddDays(1))
                points.Add(new LoanStatPoint(d.ToString("dd/MM"),
                    loans.Where(x => x.Day == d).Sum(x => x.Count),
                    returns.Where(x => x.Day == d).Sum(x => x.Count)));
        }
        return points;
    }

    public async Task<List<TopBookDto>> GetTopBooksAsync(DateTime from, DateTime to, int take = 10)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        var top = await _db.LoanItems.AsNoTracking()
            .Where(li => li.Loan!.LoanDate >= start && li.Loan.LoanDate < end)
            .GroupBy(li => li.Copy!.BookId)
            .Select(g => new { BookId = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(take)
            .ToListAsync();

        var ids = top.Select(t => t.BookId).ToList();
        var books = await _db.Books.AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .Select(b => new { b.Id, b.Title, Authors = b.BookAuthors.OrderBy(a => a.Order).Select(a => a.Author!.Name).ToList() })
            .ToListAsync();

        return top.Join(books, t => t.BookId, b => b.Id,
            (t, b) => new TopBookDto(b.Id, b.Title, string.Join(", ", b.Authors), t.Count)).ToList();
    }

    public async Task<List<OverdueDto>> GetOverdueAsync(string? search = null)
    {
        var now = Now;
        var q = _db.LoanItems.AsNoTracking()
            .Where(li => li.Status == LoanItemStatus.Borrowing && li.DueDate < now);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(li => li.Loan!.Reader!.FullName.Contains(s) || li.Loan.Reader.CardNumber.Contains(s)
                              || li.Copy!.Barcode.Contains(s) || li.Copy.Book!.Title.Contains(s));
        }
        var rows = await q.OrderBy(li => li.DueDate)
            .Select(li => new
            {
                li.Id, li.Copy!.Barcode, li.Copy.Book!.Title, li.Copy.Book.Price,
                li.Loan!.Reader!.CardNumber, li.Loan.Reader.FullName, li.Loan.Reader.Email,
                li.Loan.Reader.ReaderType!.FinePerDay, li.DueDate, li.RemindedAt,
            })
            .ToListAsync();

        return rows.Select(r =>
        {
            var days = FineCalculator.OverdueDays(r.DueDate, now);
            return new OverdueDto(r.Id, r.Barcode, r.Title, r.CardNumber, r.FullName, r.Email, r.DueDate, days,
                FineCalculator.OverdueFine(days, r.FinePerDay, r.Price), r.RemindedAt);
        }).ToList();
    }

    public async Task<List<(string Category, int Loans)>> GetCategoryStatsAsync(DateTime from, DateTime to)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        var rows = await _db.LoanItems.AsNoTracking()
            .Where(li => li.Loan!.LoanDate >= start && li.Loan.LoanDate < end)
            .GroupBy(li => li.Copy!.Book!.Category!.Name)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToListAsync();
        return rows.Select(r => (r.Name, r.Count)).ToList();
    }

    public async Task<byte[]> ExportExcelAsync(DateTime from, DateTime to)
    {
        var summary = await GetSummaryAsync();
        var stats = await GetLoanStatsAsync(from, to, (to - from).TotalDays > 62 ? "month" : "day");
        var top = await GetTopBooksAsync(from, to, 20);
        var overdue = await GetOverdueAsync();

        using var wb = new XLWorkbook();

        var ws = wb.Worksheets.Add("Tổng quan");
        ws.Cell(1, 1).Value = $"BÁO CÁO THƯ VIỆN – từ {from:dd/MM/yyyy} đến {to:dd/MM/yyyy}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        var kv = new (string, object)[]
        {
            ("Số đầu sách", summary.TotalBooks), ("Số bản sao", summary.TotalCopies), ("Đang cho mượn", summary.OnLoan),
            ("Quá hạn", summary.Overdue), ("Số độc giả", summary.Readers), ("Phí chưa thu (đ)", summary.UnpaidFines),
        };
        for (int i = 0; i < kv.Length; i++)
        {
            ws.Cell(3 + i, 1).Value = kv[i].Item1;
            ws.Cell(3 + i, 2).Value = XLCellValue.FromObject(kv[i].Item2);
        }
        ws.Column(1).Width = 24;
        ws.Column(2).Width = 16;

        var ws2 = wb.Worksheets.Add("Lượt mượn – trả");
        ws2.Cell(1, 1).InsertTable(stats.Select(s => new { ThoiGian = s.Label, LuotMuon = s.Loans, LuotTra = s.Returns }), "Stats", true);
        ws2.Columns().AdjustToContents();

        var ws3 = wb.Worksheets.Add("Top sách");
        ws3.Cell(1, 1).InsertTable(top.Select((t, i) => new { Hang = i + 1, NhanDe = t.Title, TacGia = t.Authors, SoLuot = t.LoanCount }), "Top", true);
        ws3.Columns().AdjustToContents();

        var ws4 = wb.Worksheets.Add("Quá hạn");
        ws4.Cell(1, 1).InsertTable(overdue.Select(o => new
        {
            MaBanSao = o.Barcode, NhanDe = o.Title, MaThe = o.CardNumber, DocGia = o.ReaderName,
            HanTra = o.DueDate.ToString("dd/MM/yyyy"), SoNgayQuaHan = o.OverdueDays, PhiTamTinh = o.EstimatedFine,
        }), "Overdue", true);
        ws4.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}

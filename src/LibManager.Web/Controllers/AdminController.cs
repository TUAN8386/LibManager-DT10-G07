// ============================================================
// Người thực hiện: Nguyễn Mạnh Tùng – MSSV 2410900086
// Công việc: W6-02/W6-04 – email nhắc hạn, quản trị người dùng (tuần 6, nhánh feature/tung-email-admin)
// Đề tài DT10 LibManager – Nhóm 07 – K24CNT1
// ============================================================

using System.Security.Claims;
using LibManager.Web.Data;
using LibManager.Web.Models.Entities;
using LibManager.Web.Services;
using LibManager.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LibManager.Web.Controllers;

/// <summary>Quản trị người dùng, cấu hình quy định mượn, dữ liệu hiệu năng (FR-6.3).</summary>
[Authorize(Roles = Roles.Admin)]
public class AdminController : Controller
{
    private readonly UserManager<AppUser> _users;
    private readonly LibraryDbContext _db;
    private readonly IOptions<LibraryOptions> _opt;

    public AdminController(UserManager<AppUser> users, LibraryDbContext db, IOptions<LibraryOptions> opt)
    {
        _users = users;
        _db = db;
        _opt = opt;
    }

    public async Task<IActionResult> Users(string? q)
    {
        var query = _users.Users.AsQueryable();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(u => u.Email!.Contains(q) || u.FullName.Contains(q));
        var list = await query.OrderBy(u => u.Email).Take(200).ToListAsync();
        var cards = await _db.Readers.Where(r => r.AppUserId != null).ToDictionaryAsync(r => r.AppUserId!, r => r.CardNumber);
        var rows = new List<UserRowVm>();
        foreach (var u in list)
            rows.Add(new UserRowVm
            {
                Id = u.Id, Email = u.Email!, FullName = u.FullName, Roles = await _users.GetRolesAsync(u),
                IsLockedOut = u.LockoutEnd.HasValue && u.LockoutEnd > DateTimeOffset.UtcNow,
                CardNumber = cards.GetValueOrDefault(u.Id),
            });
        ViewBag.Q = q;
        return View(rows);
    }

    public IActionResult CreateStaff() => View(new CreateStaffVm());

    [HttpPost]
    public async Task<IActionResult> CreateStaff(CreateStaffVm vm)
    {
        if (vm.Role is not (Roles.Admin or Roles.Librarian)) ModelState.AddModelError(nameof(vm.Role), "Vai trò không hợp lệ.");
        if (!ModelState.IsValid) return View(vm);
        var user = new AppUser { UserName = vm.Email, Email = vm.Email, FullName = vm.FullName, EmailConfirmed = true };
        var res = await _users.CreateAsync(user, vm.Password);
        if (!res.Succeeded)
        {
            foreach (var e in res.Errors) ModelState.AddModelError("", e.Description);
            return View(vm);
        }
        await _users.AddToRoleAsync(user, vm.Role);
        TempData["ok"] = $"Đã tạo tài khoản {vm.Email}.";
        return RedirectToAction(nameof(Users));
    }

    [HttpPost]
    public async Task<IActionResult> SetRole(string id, string role, bool add)
    {
        var user = await _users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (role is not (Roles.Admin or Roles.Librarian or Roles.Reader)) return BadRequest();
        if (!add && role == Roles.Admin && user.Id == _users.GetUserId(User))
        {
            TempData["err"] = "Không thể tự gỡ vai trò Quản trị viên của chính mình.";
            return RedirectToAction(nameof(Users));
        }
        var res = add ? await _users.AddToRoleAsync(user, role) : await _users.RemoveFromRoleAsync(user, role);
        TempData[res.Succeeded ? "ok" : "err"] = res.Succeeded ? "Đã cập nhật vai trò." : string.Join(" ", res.Errors.Select(e => e.Description));
        return RedirectToAction(nameof(Users));
    }

    [HttpPost]
    public async Task<IActionResult> ToggleLockout(string id)
    {
        var user = await _users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (user.Id == _users.GetUserId(User)) { TempData["err"] = "Không thể tự khóa tài khoản của mình."; return RedirectToAction(nameof(Users)); }
        bool locked = user.LockoutEnd.HasValue && user.LockoutEnd > DateTimeOffset.UtcNow;
        await _users.SetLockoutEnabledAsync(user, true);
        await _users.SetLockoutEndDateAsync(user, locked ? null : DateTimeOffset.UtcNow.AddYears(100));
        TempData["ok"] = locked ? "Đã mở khóa tài khoản." : "Đã khóa tài khoản.";
        return RedirectToAction(nameof(Users));
    }

    // ---- Quy định mượn theo loại độc giả
    public async Task<IActionResult> ReaderTypes()
    {
        ViewBag.Options = _opt.Value;
        return View(await _db.ReaderTypes.OrderBy(t => t.Id).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> SaveReaderType(ReaderType vm)
    {
        if (!ModelState.IsValid) { TempData["err"] = "Giá trị không hợp lệ."; return RedirectToAction(nameof(ReaderTypes)); }
        if (vm.Id == 0) _db.ReaderTypes.Add(new ReaderType { Name = vm.Name, MaxBooks = vm.MaxBooks, LoanDays = vm.LoanDays, MaxRenewals = vm.MaxRenewals, FinePerDay = vm.FinePerDay });
        else
        {
            var t = await _db.ReaderTypes.FindAsync(vm.Id);
            if (t is null) return NotFound();
            t.Name = vm.Name; t.MaxBooks = vm.MaxBooks; t.LoanDays = vm.LoanDays; t.MaxRenewals = vm.MaxRenewals; t.FinePerDay = vm.FinePerDay;
        }
        await _db.SaveChangesAsync();
        TempData["ok"] = "Đã lưu quy định mượn.";
        return RedirectToAction(nameof(ReaderTypes));
    }

    // ---- Dữ liệu hiệu năng (NFR-08)
    public async Task<IActionResult> Performance()
    {
        ViewBag.Copies = await _db.BookCopies.IgnoreQueryFilters().CountAsync();
        ViewBag.Books = await _db.Books.IgnoreQueryFilters().CountAsync();
        ViewBag.Sample = await _db.BookCopies.OrderByDescending(c => c.Id).Select(c => c.Barcode).Take(5).ToListAsync();
        return View();
    }

    [HttpPost]
    public async Task<IActionResult> GeneratePerformance(int target = 50_000, CancellationToken ct = default)
    {
        target = Math.Clamp(target, 1_000, 200_000);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _db.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
        int created = await DbSeeder.GeneratePerformanceDataAsync(_db, target, ct);
        TempData["ok"] = created == 0
            ? $"CSDL đã có từ {target:N0} bản sao trở lên."
            : $"Đã tạo thêm {created:N0} bản sao trong {sw.Elapsed.TotalSeconds:N1} giây.";
        return RedirectToAction(nameof(Performance));
    }

    /// <summary>
    /// Đo hiệu năng tra cứu phía máy chủ: tra ngẫu nhiên N mã bản sao, tính p50/p95/max (NFR-08).
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> RunBenchmark([FromServices] ICopyLookupService lookup, int samples = 200)
    {
        samples = Math.Clamp(samples, 20, 2000);
        int total = await _db.BookCopies.CountAsync();
        if (total == 0) { TempData["err"] = "Chưa có bản sao để đo."; return RedirectToAction(nameof(Performance)); }
        var rnd = new Random();
        var codes = new List<string>();
        for (int i = 0; i < samples; i++)
            codes.Add(await _db.BookCopies.AsNoTracking().OrderBy(c => c.Id).Skip(rnd.Next(total)).Select(c => c.Barcode).FirstAsync());

        await lookup.LookupAsync(codes[0]);                 // làm nóng (JIT, kết nối, kế hoạch truy vấn)
        var times = new List<double>();
        var sw = new System.Diagnostics.Stopwatch();
        foreach (var code in codes)
        {
            sw.Restart();
            var r = await lookup.LookupAsync(code);
            sw.Stop();
            if (r.Found) times.Add(sw.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        double P(double q) => times[Math.Min(times.Count - 1, (int)Math.Ceiling(q * times.Count) - 1)];
        TempData[P(0.95) < 300 ? "ok" : "err"] =
            $"Đã đo {times.Count} lượt tra cứu trên {total:N0} bản sao: p50 = {P(0.5):N1} ms, p95 = {P(0.95):N1} ms, max = {times[^1]:N1} ms " +
            (P(0.95) < 300 ? "→ ĐẠT NFR-08 (< 300 ms)." : "→ CHƯA ĐẠT NFR-08.");
        return RedirectToAction(nameof(Performance));
    }

    public async Task<IActionResult> ScanLogs()
    {
        var logs = await _db.ScanLogs.AsNoTracking().OrderByDescending(s => s.Id).Take(300).ToListAsync();
        return View(logs);
    }
}

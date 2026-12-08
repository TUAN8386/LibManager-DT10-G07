// ============================================================
// Người thực hiện: Đinh Anh Tuấn – MSSV 2410900083
// Công việc: W7-04 – đăng ký DI, middleware, tích hợp các phân hệ (tuần 7, nhánh feature/tuan-tich-hop)
// Đề tài DT10 LibManager – Nhóm 07 – K24CNT1
// ============================================================

using System.Text.Json;
using LibManager.Web.Data;
using LibManager.Web.Models.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace LibManager.Web.Services;

// ===================================================== Nhật ký quét (FR-7.5)
public interface IScanLogService
{
    Task LogAsync(string code, string codeType, string result, int durationMs, string? userId, string? workstation);
}

public class ScanLogService : IScanLogService
{
    private readonly LibraryDbContext _db;
    private readonly LibraryOptions _opt;

    public ScanLogService(LibraryDbContext db, IOptions<LibraryOptions> opt)
    {
        _db = db;
        _opt = opt.Value;
    }

    public async Task LogAsync(string code, string codeType, string result, int durationMs, string? userId, string? workstation)
    {
        if (!_opt.EnableScanLog) return;
        _db.ScanLogs.Add(new ScanLog
        {
            Code = code.Length > 64 ? code[..64] : code,
            CodeType = codeType, Result = result, DurationMs = durationMs, UserId = userId,
            Workstation = workstation is { Length: > 50 } ? workstation[..50] : workstation,
        });
        await _db.SaveChangesAsync();
    }
}

// ===================================================== Tra cứu ISBN (Open Library – mức Could)
public record IsbnInfo(string Isbn, string? Title, List<string> Authors, string? Publisher, int? PublishYear, string? CoverUrl);

public interface IIsbnInfoService
{
    Task<IsbnInfo?> LookupAsync(string isbn, CancellationToken ct = default);
}

public class OpenLibraryIsbnService : IIsbnInfoService
{
    private readonly HttpClient _http;
    private readonly ILogger<OpenLibraryIsbnService> _log;

    public OpenLibraryIsbnService(HttpClient http, ILogger<OpenLibraryIsbnService> log)
    {
        _http = http;
        _log = log;
    }

    public async Task<IsbnInfo?> LookupAsync(string isbn, CancellationToken ct = default)
    {
        if (!BarcodeRules.IsValidIsbn13(isbn)) return null;
        try
        {
            // https://openlibrary.org/api/books?bibkeys=ISBN:...&format=json&jscmd=data
            var url = $"api/books?bibkeys=ISBN:{isbn}&format=json&jscmd=data";
            using var doc = JsonDocument.Parse(await _http.GetStringAsync(url, ct));
            if (!doc.RootElement.TryGetProperty($"ISBN:{isbn}", out var b)) return null;

            string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var authors = b.TryGetProperty("authors", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Select(x => Str(x, "name")).Where(x => x != null).Select(x => x!).ToList()
                : new List<string>();
            string? publisher = b.TryGetProperty("publishers", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() > 0
                ? Str(p[0], "name") : null;
            int? year = null;
            var date = Str(b, "publish_date");
            if (date != null)
            {
                var digits = new string(date.Where(char.IsDigit).ToArray());
                if (digits.Length >= 4 && int.TryParse(digits[^4..], out var y) && y > 1400 && y < 2200) year = y;
            }
            string? cover = b.TryGetProperty("cover", out var c) ? Str(c, "medium") : null;
            return new IsbnInfo(isbn, Str(b, "title"), authors, publisher, year, cover);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Không tra được ISBN {Isbn} từ Open Library", isbn);
            return null;
        }
    }
}

// ===================================================== Thông báo lỗi Identity tiếng Việt
public class VietnameseIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError DuplicateEmail(string email) => new() { Code = nameof(DuplicateEmail), Description = $"Email {email} đã được sử dụng." };
    public override IdentityError DuplicateUserName(string userName) => new() { Code = nameof(DuplicateUserName), Description = $"Tên đăng nhập {userName} đã tồn tại." };
    public override IdentityError InvalidEmail(string? email) => new() { Code = nameof(InvalidEmail), Description = "Email không hợp lệ." };
    public override IdentityError PasswordMismatch() => new() { Code = nameof(PasswordMismatch), Description = "Mật khẩu không đúng." };
    public override IdentityError PasswordTooShort(int length) => new() { Code = nameof(PasswordTooShort), Description = $"Mật khẩu phải có ít nhất {length} ký tự." };
    public override IdentityError PasswordRequiresUpper() => new() { Code = nameof(PasswordRequiresUpper), Description = "Mật khẩu phải có ít nhất một chữ hoa." };
    public override IdentityError PasswordRequiresLower() => new() { Code = nameof(PasswordRequiresLower), Description = "Mật khẩu phải có ít nhất một chữ thường." };
    public override IdentityError PasswordRequiresDigit() => new() { Code = nameof(PasswordRequiresDigit), Description = "Mật khẩu phải có ít nhất một chữ số." };
    public override IdentityError InvalidToken() => new() { Code = nameof(InvalidToken), Description = "Liên kết đã hết hạn hoặc không hợp lệ." };
    public override IdentityError UserAlreadyInRole(string role) => new() { Code = nameof(UserAlreadyInRole), Description = $"Người dùng đã có vai trò {role}." };
}

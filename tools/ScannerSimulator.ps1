# ============================================================
# Người thực hiện: Bùi Văn Long – MSSV 2410900047
# Công việc: W6-06/W6-07 – đo hiệu năng, nhật ký quét, công cụ giả lập quét (tuần 6, nhánh feature/long-hieu-nang)
# Đề tài DT10 LibManager – Nhóm 07 – K24CNT1
# ============================================================

<#
.SYNOPSIS
  Giả lập máy quét mã vạch dạng giả lập bàn phím (keyboard wedge) trên Windows.

.DESCRIPTION
  Máy quét thật "gõ" chuỗi mã rất nhanh rồi nhấn Enter. Script này làm đúng như vậy bằng SendKeys:
  chọn mã → có 3 giây để bấm vào cửa sổ trình duyệt LibManager → script gõ mã với tốc độ cấu hình.
  Dùng khi nhóm/hội đồng không có máy quét thật. Chạy:  powershell -ExecutionPolicy Bypass -File tools\ScannerSimulator.ps1

.PARAMETER DelayMs
  Khoảng cách giữa 2 ký tự (mặc định 10 ms – giống máy quét). Đặt 150 để mô phỏng người gõ tay.
#>
param(
    [int]$DelayMs = 10,
    [ValidateSet('Enter', 'Tab')][string]$Suffix = 'Enter'
)

Add-Type -AssemblyName System.Windows.Forms
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$codes = [ordered]@{
    '1'  = @('DG24000001', 'Thẻ – Nguyễn Văn An (được mượn)')
    '2'  = @('DG24000002', 'Thẻ – Trần Thị Bình (có sách quá hạn)')
    '3'  = @('DG24000004', 'Thẻ – Phạm Quốc Dũng (thẻ hết hạn)')
    '4'  = @('DG24000005', 'Thẻ – Hoàng Thu Hà (thẻ bị khóa)')
    '5'  = @('DG24000006', 'Thẻ – Vũ Đức Huy (nợ phí vượt ngưỡng)')
    '6'  = @('DG24000007', 'Thẻ – Đặng Ngọc Lan (có sách đặt giữ)')
    '7'  = @('BS0000000448', 'Bản sao – Tắt đèn (sẵn sàng)')
    '8'  = @('BS0000000638', 'Bản sao – Ông già và biển cả (sẵn sàng)')
    '9'  = @('BS0000000885', 'Bản sao – Sapiens (sẵn sàng)')
    '10' = @('BS0000000018', 'Bản sao – Clean Code (đang được mượn)')
    '11' = @('BS0000000414', 'Bản sao – Số đỏ (đang mượn, quá hạn)')
    '12' = @('BS0000000307', 'Bản sao – Code Complete (đặt giữ cho DG24000007)')
    '13' = @('BS0000000968', 'Bản sao – Từ điển Oxford (chỉ đọc tại chỗ)')
    '14' = @('BS0000000449', 'Mã sai chữ số kiểm tra')
    '15' = @('9786041703339', 'ISBN trên bìa sách Tắt đèn')
    '16' = @('CMD-CONFIRM', 'Mã lệnh – Xác nhận lập phiếu')
    '17' = @('CMD-CHECKIN', 'Mã lệnh – Chuyển sang chế độ trả')
}

function Send-Code([string]$code) {
    Write-Host "  Bấm vào cửa sổ trình duyệt trong 3 giây..." -ForegroundColor Yellow
    for ($i = 3; $i -ge 1; $i--) { Write-Host "  $i" -NoNewline; Start-Sleep -Milliseconds 1000 }
    Write-Host ""
    foreach ($ch in $code.ToCharArray()) {
        $k = [string]$ch
        if ('+^%~(){}[]'.Contains($k)) { $k = '{' + $k + '}' }   # ký tự đặc biệt của SendKeys
        [System.Windows.Forms.SendKeys]::SendWait($k)
        Start-Sleep -Milliseconds $DelayMs
    }
    [System.Windows.Forms.SendKeys]::SendWait("{$($Suffix.ToUpper())}")
    Write-Host "  Đã gửi: $code (+$Suffix, $DelayMs ms/ký tự)" -ForegroundColor Green
}

Write-Host "=== Giả lập máy quét mã vạch – LibManager (DT10, Nhóm 07) ===" -ForegroundColor Cyan
Write-Host "Lưu ý: tắt bộ gõ tiếng Việt (Unikey/EVKey về chế độ E) trước khi quét." -ForegroundColor DarkYellow
while ($true) {
    Write-Host ""
    foreach ($k in $codes.Keys) { Write-Host ("{0,3}. {1,-14} {2}" -f $k, $codes[$k][0], $codes[$k][1]) }
    Write-Host "  m. Nhập mã tùy ý     q. Thoát"
    $choice = Read-Host "Chọn"
    if ($choice -eq 'q') { break }
    if ($choice -eq 'm') { $c = Read-Host "Mã"; if ($c) { Send-Code $c.Trim() }; continue }
    if ($codes.Contains($choice)) { Send-Code $codes[$choice][0] } else { Write-Host "Lựa chọn không hợp lệ." -ForegroundColor Red }
}

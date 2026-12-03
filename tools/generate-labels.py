# ============================================================
# Người thực hiện: Bùi Văn Long – MSSV 2410900047
# Công việc: W6-06/W6-07 – đo hiệu năng, nhật ký quét, công cụ giả lập quét (tuần 6, nhánh feature/long-hieu-nang)
# Đề tài DT10 LibManager – Nhóm 07 – K24CNT1
# ============================================================

"""
Sinh file PDF nhãn mã vạch cho dữ liệu mẫu của LibManager (đọc cùng file seed với ứng dụng).
  python tools/generate-labels.py
Kết quả: tools/labels/NhanMaVach-DuLieuMau.pdf  (thẻ độc giả, mã lệnh tại quầy, nhãn toàn bộ bản sao)
Yêu cầu: pip install reportlab
"""
import json, os, sys
from datetime import date, timedelta
from reportlab.lib.pagesizes import A4
from reportlab.lib.units import mm
from reportlab.pdfgen import canvas
from reportlab.graphics.barcode import code128
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SEED = os.path.join(ROOT, "src", "LibManager.Web", "Data", "SeedData", "library-seed.json")
OUT = os.path.join(ROOT, "tools", "labels", "NhanMaVach-DuLieuMau.pdf")

def find_font():
    for p in [r"C:\Windows\Fonts\arial.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/Library/Fonts/Arial.ttf"]:
        if os.path.exists(p): return p
    sys.exit("Không tìm thấy font Unicode (Arial/DejaVu).")

font = find_font()
pdfmetrics.registerFont(TTFont("U", font))
bold = font.replace("DejaVuSans.ttf", "DejaVuSans-Bold.ttf").replace("arial.ttf", "arialbd.ttf")
pdfmetrics.registerFont(TTFont("UB", bold if os.path.exists(bold) else font))

def luhn(payload):
    s, dbl = 0, True
    for ch in reversed(payload):
        d = int(ch)
        if dbl:
            d *= 2
            if d > 9: d -= 9
        s += d; dbl = not dbl
    return (10 - s % 10) % 10

def copy_barcode(seq):
    p = f"{seq:09d}"
    return "BS" + p + str(luhn(p))

data = json.load(open(SEED, encoding="utf-8"))
types = {t["code"]: t["name"] for t in data["readerTypes"]}
copies, seq = [], 1
for b in data["books"]:
    for _ in range(b["copies"]):
        copies.append((copy_barcode(seq), b["title"], b["shelf"])); seq += 1

W, H = A4
c = canvas.Canvas(OUT, pagesize=A4)
c.setTitle("Nhãn mã vạch dữ liệu mẫu – LibManager")

def header(title, note):
    c.setFont("UB", 13); c.drawString(12 * mm, H - 14 * mm, title)
    c.setFont("U", 8.5); c.setFillGray(0.35); c.drawString(12 * mm, H - 19 * mm, note); c.setFillGray(0)

def grid(items, cols, rows, lw, lh, draw, title, note):
    per = cols * rows
    for start in range(0, len(items), per):
        header(title, note)
        x0 = (W - cols * lw) / 2; y0 = H - 24 * mm
        for i, it in enumerate(items[start:start + per]):
            col, row = i % cols, i // cols
            x, y = x0 + col * lw, y0 - (row + 1) * lh
            c.setDash(2, 2); c.setStrokeGray(0.75); c.roundRect(x + 1.5 * mm, y + 1.5 * mm, lw - 3 * mm, lh - 3 * mm, 2.5 * mm); c.setDash()
            draw(it, x, y, lw, lh)
        c.showPage()

def fit(text, fontname, size, maxw):
    while pdfmetrics.stringWidth(text, fontname, size) > maxw and len(text) > 4:
        text = text[:-2].rstrip() + "…" if not text.endswith("…") else text[:-2] + "…"
    return text

def barcode(code, x, y, w, h):
    bc = code128.Code128(code, barHeight=h, barWidth=0.3 * mm, humanReadable=False, quiet=False)
    scale = min(1, w / bc.width)
    c.saveState(); c.translate(x + (w - bc.width * scale) / 2, y); c.scale(scale, 1); bc.drawOn(c, 0, 0); c.restoreState()

def draw_card(r, x, y, lw, lh):
    c.setFont("U", 7); c.setFillGray(0.35); c.drawCentredString(x + lw / 2, y + lh - 8 * mm, "THẺ THƯ VIỆN LIBMANAGER – TRƯỜNG ĐH NGUYỄN TRÃI"); c.setFillGray(0)
    c.setFont("UB", 12); c.drawCentredString(x + lw / 2, y + lh - 14 * mm, r["name"])
    c.setFont("U", 8); exp = (date.today() + timedelta(days=r["validDays"])).strftime("%d/%m/%Y")
    c.drawCentredString(x + lw / 2, y + lh - 18.5 * mm, f'{types[r["type"]]} · HSD (dữ liệu mẫu) {exp}' + (" · ĐANG KHÓA" if r["locked"] else ""))
    barcode(r["card"], x + 6 * mm, y + 10 * mm, lw - 12 * mm, 13 * mm)
    c.setFont("U", 10); c.drawCentredString(x + lw / 2, y + 5 * mm, r["card"])

def draw_copy(it, x, y, lw, lh):
    code, title, shelf = it
    c.setFont("U", 6); c.setFillGray(0.4); c.drawCentredString(x + lw / 2, y + lh - 6 * mm, "THƯ VIỆN LIBMANAGER"); c.setFillGray(0)
    c.setFont("UB", 7.2); c.drawCentredString(x + lw / 2, y + lh - 9.5 * mm, fit(title, "UB", 7.2, lw - 8 * mm))
    barcode(code, x + 4 * mm, y + 9 * mm, lw - 8 * mm, 10 * mm)
    c.setFont("U", 8); c.drawCentredString(x + lw / 2, y + 5 * mm, f"{code}   ·   Kệ {shelf}")

def draw_cmd(it, x, y, lw, lh):
    code, label = it
    c.setFont("UB", 13); c.drawCentredString(x + lw / 2, y + lh - 12 * mm, label)
    barcode(code, x + 8 * mm, y + 11 * mm, lw - 16 * mm, 14 * mm)
    c.setFont("U", 10); c.drawCentredString(x + lw / 2, y + 5 * mm, code)

grid(data["readers"], 2, 5, 92 * mm, 52 * mm, draw_card, "Thẻ độc giả – dữ liệu mẫu",
     "Dùng để demo/kiểm thử quét thẻ tại quầy. Thẻ DG24000002, 04, 05, 06 cố ý bị chặn mượn (xem kịch bản kiểm thử).")
grid([("CMD-CONFIRM", "XÁC NHẬN LẬP PHIẾU"), ("CMD-CANCEL", "HỦY / LÀM MỚI"), ("CMD-CHECKOUT", "CHẾ ĐỘ MƯỢN"), ("CMD-CHECKIN", "CHẾ ĐỘ TRẢ")],
     2, 5, 92 * mm, 52 * mm, draw_cmd, "Mã lệnh tại quầy lưu thông", "Dán cạnh máy quét: quét mã lệnh thay cho phím F9 / Esc / F2 / F4.")
grid(copies, 3, 8, 64 * mm, 33.5 * mm, draw_copy, "Nhãn bản sao – dữ liệu mẫu",
     f"{len(copies)} nhãn, khớp với dữ liệu seed (BS + 9 số tuần tự + 1 chữ số kiểm tra Luhn). In giấy decal A4, tỷ lệ 100%.")
c.save()
print("Đã tạo", OUT, "–", len(data["readers"]), "thẻ,", len(copies), "nhãn bản sao")

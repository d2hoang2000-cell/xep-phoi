<h1 align="center">🧩 Xếp Phôi Tự Động & Xuất DXF SolidWorks</h1>

<p align="center">
  <img src="https://img.shields.io/badge/C%23-.NET%20Framework%204.x-512BD4?style=for-the-badge" alt="C# .NET Framework 4.x" />
  <img src="https://img.shields.io/badge/UI-WinForms-0078D4?style=for-the-badge" alt="WinForms" />
  <img src="https://img.shields.io/badge/SolidWorks-VBA%20Macro-E31837?style=for-the-badge" alt="SolidWorks VBA Macro" />
  <img src="https://img.shields.io/badge/CAD-DXF%20R12%20%26%20CADian%20LISP-2EA44F?style=for-the-badge" alt="DXF R12 and CADian LISP" />
  <img src="https://img.shields.io/badge/Portable-Single%20EXE-FF8C00?style=for-the-badge" alt="Portable Single EXE" />
</p>

<p align="center">
  <a href="#-tổng-quan">🎯 Tổng quan</a> •
  <a href="#-quy-trình-làm-việc-khép-kín">🔄 Quy trình</a> •
  <a href="#-tính-năng-nổi-bật">✨ Tính năng</a> •
  <a href="#-phím-tắt--thao-tác-trên-sơ-đồ-2d">🖱️ Thao tác & Phím tắt</a> •
  <a href="#-cấu-trúc-mã-nguồn">📁 Cấu trúc</a> •
  <a href="#-cài-đặt--biên-dịch">⚡ Cài đặt & Biên dịch</a>
</p>

---

## 🎯 Tổng quan

Bộ giải pháp tự động hóa từ **SolidWorks → CADian → Xếp Phôi (`XepPhoi.exe`)** giúp xuất toàn bộ chi tiết kim loại tấm ra DXF, gộp bản vẽ tổng theo từng nhóm vật liệu/độ dày, và tính nhanh **một bộ (hoặc nhiều bộ) chi tiết cần bao nhiêu tấm phôi** trên sơ đồ 2D True-Shape trực quan.

> [!NOTE]
> `XepPhoi.exe` được biên dịch thành **1 file `.exe` độc lập duy nhất** (đã nhúng sẵn icon `xep_phoi.ico`), chạy trực tiếp trên Windows 7/10/11 không cần cài đặt. Có thể copy riêng `XepPhoi.exe` sang máy khác hoặc mở song song nhiều cửa sổ cùng lúc.

---

## 🔄 Quy trình làm việc khép kín

```mermaid
flowchart LR
    SW["SolidWorks Assembly / Part"] -->|"Chạy 1 lệnh Macro_Duc"| DXF["Xuất CAD\\Vật liệu Độ dày\\*.dxf"]
    SW -->|"Đếm SL (Assembly × Cut-List)"| CSV["Ghi CAD\\xep_phoi_list.csv"]
    DXF -->|"Tự gọi AutoLISP"| CAD["CADian gộp *_TOTAL.dwg"]
    CSV -->|"Hỏi Yes/No mở ngay"| XP["XepPhoi.exe tự nạp bảng"]
    XP -->|"Xếp phôi True-Shape"| OUT["Đếm số tấm + Xuất sơ đồ DXF R12"]
```

---

## ✨ Tính năng nổi bật

### 1. Phần mềm Xếp Phôi (`XepPhoi.exe`)
- **Nạp dữ liệu đa dạng:** Kéo thả hoặc chọn file **`.dxf`**, **`.dwg`**, **danh sách `xep_phoi_list.csv`**, **cả thư mục `CAD\`**, hoặc **`+ Nhập tay`** hình chữ nhật.
- **Chỉnh sửa bảng nhanh như Excel:** Bôi đen nhiều ô cùng cột (`Vật liệu`, `Dày (mm)`, `SL`) gõ giá trị mới nhấn **Enter** để áp dụng hàng loạt; hỗ trợ **`Ctrl + C` / `Ctrl + V`** và **`Ctrl + Z` / `Ctrl + Y`**.
- **Nhóm theo Vật liệu + Độ dày:** Tự phân cụm `SS400 2mm`, `5052-H32 1.5mm`... và có chế độ **`Xem chi tiết`** trước khi xếp.
- **Tối ưu xếp phôi True-Shape:**
  - 3 khổ chuẩn (`1220 x 2500`, `1250 x 2500`, `1500 x 3000`), **`+ Thêm khổ`** tùy chỉnh, **`Xóa khổ`**, tick nhiều khổ để tự phối hợp chọn khổ lợi tôn nhất.
  - Ghép cặp xoay **`180°`** úp vào nhau (quét 4 hướng `+X/-X/+Y/-Y`), thử đa thứ tự MaxRects, chèn khe hở & lỗ rỗng chi tiết lớn, chạy luồng nền không treo giao diện.
- **Xuất DXF chuẩn R12 (`AC1009`):** Tỉ lệ `1:1` (mm), giữ tiêu đề từng tấm `TAM #...`, tự hỏi xác nhận nếu trùng file.

### 2. Macro SolidWorks (`XUAT DXF CAD\`)
- Tự xuất chi tiết kim loại tấm ra `.dxf` theo `CAD\<Vật liệu> <Độ dày>\<TênFile>.dxf`, chống ghi đè multi-body, hỏi xác nhận nếu trùng file `.dxf`/`.dwg` cũ hoặc trùng `*_TOTAL.dwg` (*Yes* ghi đè / *No* lưu `_TOTAL_2`, `_TOTAL_3`... / *Cancel* hủy).
- Tự gọi CADian gộp bản vẽ tổng tỉ lệ `1:1` và tạo `CAD\xep_phoi_list.csv` kèm hộp thoại hỏi mở ngay **`XepPhoi.exe`**.

---

## 🖱️ Phím tắt & thao tác trên sơ đồ 2D

| Thao tác / Phím | Chức năng |
| :--- | :--- |
| **Kéo chuột trái (Trái → Phải)** | Quét chọn khung **xanh dương** (chọn chi tiết nằm trọn trong khung) |
| **Kéo chuột trái (Phải → Trái)** | Quét chọn khung **xanh lá nét đứt** (chọn cả chi tiết chạm khung) |
| **Bấm chọn rồi kéo chuột trái** | Kéo di chuyển 1 chi tiết hoặc cả cụm đang chọn (có hút dính; giữ **`Alt`** để kéo tự do) |
| **`Ctrl` / `Shift` + Bấm hoặc Quét** | Chọn thêm hoặc bỏ bớt chi tiết; **`Esc`** để bỏ chọn |
| **`R`** / **`Q`** / **`E`** | Xoay 90° / -5° / +5° (giữ **`Shift`** xoay ±1°) quanh tâm chung của cụm |
| **`Delete`** | Xóa các chi tiết đang chọn khỏi tấm phôi (hỗ trợ **`Ctrl + Z`** hoàn tác) |
| **Nút `Đo (M)` / Phím `M`** | Đo khoảng cách `mm` (`ΔX • ΔY`) có bắt dính đỉnh/góc; giữ **`Shift`** khóa ngang/dọc, **`Alt`** đo tự do |
| **Cuộn chuột / Chuột giữa hoặc phải / `F`** | Zoom / Pan bản vẽ / Vừa khung |

---

## 📁 Cấu trúc mã nguồn

```text
XEP PHOI/
├── src/                        # Mã nguồn C# (.NET Framework 4.x WinForms)
│   ├── Program.cs              # Điểm khởi chạy & nhận tham số dòng lệnh
│   ├── MainForm.cs             # Giao diện, bảng chi tiết, CSV/Folder import, Undo/Redo
│   ├── PreviewCanvas.cs        # Vẽ 2D, quét chọn CAD, đo kích thước, snap & va chạm
│   ├── NestingEngine.cs        # Thuật toán xếp phôi True-Shape & ghép cặp 180°
│   ├── DxfParser.cs            # Đọc & bóc tách biên dạng DXF
│   ├── DwgConverter.cs         # Chuyển đổi DWG qua CADian / AutoCAD / ODA
│   ├── DxfWriter.cs            # Xuất sơ đồ xếp phôi chuẩn DXF R12
│   └── Models.cs               # Mô hình hình học, chi tiết, tấm phôi
├── assets/
│   └── xep_phoi.ico            # Biểu tượng ứng dụng đa độ phân giải (16/32/48/256)
├── tests/
│   └── TestRunner.cs           # Bộ 17 bài kiểm tra tự động
├── XUAT DXF CAD/               # Macro SolidWorks & AutoLISP CADian
│   ├── Macro_Duc.bas           # Mã nguồn VBA SolidWorks
│   ├── XUAT DXF DUC.swp        # File macro SolidWorks
│   ├── GopBanVe_CADian.lsp     # Script AutoLISP gộp bản vẽ tổng
│   └── README.md               # Hướng dẫn chi tiết riêng cho phần Macro
├── build.ps1                   # Script biên dịch ra XepPhoi.exe
└── XepPhoi.exe                 # File chạy độc lập (portable)
```

---

## ⚡ Cài đặt & Biên dịch

### Biên dịch lại `XepPhoi.exe`
```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

> [!TIP]
> Không cần cài Visual Studio — `build.ps1` dùng sẵn `csc.exe` của .NET Framework 4.x có sẵn trên Windows.

### Cập nhật Macro vào SolidWorks
> [!IMPORTANT]
> SolidWorks chỉ chạy code đã lưu bên trong `XUAT DXF DUC.swp`. Sau khi sửa `Macro_Duc.bas`, mở **SolidWorks → Tools → Macro → Edit...** chọn `XUAT DXF DUC.swp`, xóa module cũ, **Import File...** chọn `Macro_Duc.bas` và nhấn **`Ctrl + S`** để lưu lại.

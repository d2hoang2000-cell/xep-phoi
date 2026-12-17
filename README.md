[Uploading README_XEP_PHOI.md…]()
# Xếp Phôi Đơn Giản (`XepPhoi.exe`)

Phần mềm Windows Desktop độc lập, chạy trực tiếp không cần cài đặt — tự động xếp phôi 2D True-Shape để tính nhanh **một bộ (hoặc nhiều bộ) chi tiết cần dùng bao nhiêu tấm phôi theo từng Vật liệu + Độ dày**, đồng thời kết nối trực tiếp với macro xuất DXF từ SolidWorks.

---

## Tính năng chính

- **Nạp chi tiết linh hoạt:**
  - Kéo thả trực tiếp hoặc chọn file **`.dxf`**, **`.dwg`**, **danh sách `xep_phoi_list.csv`** hoặc **cả thư mục `CAD\`**.
  - Nhận tham số dòng lệnh từ macro SolidWorks (`XUAT DXF CAD\Macro_Duc.bas`) để tự điền sẵn `Tên chi tiết`, `Vật liệu`, `Độ dày`, `SL`.
  - Nút **`+ Nhập tay`**: thêm nhanh chi tiết hình chữ nhật khi không có file CAD.
  - File `.dwg` được hỗ trợ chuyển đổi tự động qua **CADian / AutoCAD / ZWCAD đang mở**, **CADian (`C:\CADian\...\Icad.exe`)**, hoặc **ODA File Converter**.
- **Chỉnh sửa bảng nhanh như Excel:**
  - Sửa trực tiếp `Tên chi tiết`, `Vật liệu`, `Dày (mm)`, `SL` (và `Dài`/`Rộng` cho chi tiết nhập tay).
  - Bôi đen nhiều ô cùng cột (`Vật liệu`, `Dày (mm)`, `SL`) rồi gõ giá trị mới nhấn **Enter** để áp dụng hàng loạt.
  - Hỗ trợ **`Ctrl + C` / `Ctrl + V`** sao chép/dán giá trị giữa các ô và **`Ctrl + Z` / `Ctrl + Y`** hoàn tác/làm lại.
- **Xem trước & nhóm vật liệu:**
  - Tự động nhóm theo cấu trúc **`<Vật liệu> <Độ dày>mm`** (ví dụ `SS400 2mm`, `5052-H32 1.5mm`).
  - Nút **`Xem chi tiết` / `Xem sơ đồ phôi`** để xem trước hình dạng và kích thước từng chi tiết theo từng nhóm trước khi xếp.
- **Khổ phôi & tối ưu xếp phôi:**
  - 3 khổ tiêu chuẩn mặc định: **`1220 x 2500`**, **`1250 x 2500`**, **`1500 x 3000`**; hỗ trợ **`+ Thêm khổ`** tùy chỉnh và **`Xóa khổ`** (`Delete`).
  - Tick chọn nhiều khổ cùng lúc để phần mềm tự phối hợp chọn khổ lợi tôn nhất cho từng tấm.
  - Chỉnh được **Mạch cắt (mm)**, **Lề bìa (mm)**, **Số bộ (`×SL`)** và **Bước xoay** (`90°`, `45°`, `15°`, `5°`).
  - Thuật toán **True-Shape**: ghép cặp xoay `180°` úp vào nhau (tìm kiếm cả 4 hướng), thử đa thứ tự MaxRects, chèn khe hở & lỗ rỗng bên trong chi tiết lớn, chạy luồng nền không treo giao diện.
- **Thao tác trực quan trên sơ đồ 2D (kiểu AutoCAD):**
  - Cuộn chuột để **Zoom**, kéo chuột giữa / chuột phải để **Pan**, nhấn **`F`** để vừa khung.
  - **Kéo chuột trái quét chọn**: kéo **trái → phải** (khung xanh dương nét liền) chọn chi tiết nằm trọn trong khung; kéo **phải → trái** (khung xanh lá nét đứt) chọn cả chi tiết chạm khung.
  - **Bấm chọn 1 lần rồi kéo** để dời 1 chi tiết hoặc cả cụm đang chọn (tự hút dính theo mạch cắt, giữ **`Alt`** để kéo tự do).
  - Giữ **`Ctrl` / `Shift`** để chọn thêm hoặc bỏ bớt; **`Esc`** để bỏ chọn.
  - Nhấn **`R`** (xoay 90°), **`Q` / `E`** (±5°, giữ `Shift` ±1°), hoặc nhập góc xoay cả cụm quanh tâm chung; nhấn **`Delete`** để xóa các chi tiết đang chọn trên tấm (hỗ trợ `Ctrl + Z`).
  - **Đo kích thước (`Đo (M)` / phím `M`)**: bấm chọn 2 điểm để đo khoảng cách thực tế (`mm`, kèm `ΔX • ΔY` khi đo chéo), tự bắt dính góc/đỉnh chi tiết và góc tấm phôi; giữ **`Shift`** để khóa ngang/dọc, **`Alt`** để đo tự do, **`Esc`** hoặc **`M`** để thoát.
  - Tự tô màu theo mã chi tiết và báo đỏ nếu bị chồng lấn biên dạng thực tế.
- **Xuất DXF:** bấm **`Xuất DXF`** để lưu sơ đồ xếp phôi chuẩn AutoCAD R12 (`AC1009`), tỉ lệ `1:1` (mm), gồm khung phôi, lề bìa, biên dạng chi tiết, lỗ cắt và tiêu đề từng tấm (`TAM #...`); tự hỏi xác nhận nếu trùng tên file.

---

## Cách dùng & Biên dịch

1. **Chạy trực tiếp:** Mở **`XepPhoi.exe`** (có thể copy riêng file `XepPhoi.exe` sang máy Windows khác chạy độc lập, không cần copy kèm `src`).
2. **Nạp chi tiết:** Mở từ lời nhắc của SolidWorks macro, kéo thả file `.dxf`/`.dwg`/`.csv`/thư mục vào cửa sổ, hoặc bấm **`+ Thêm DXF/DWG`** / **`+ Nhập tay`**.
3. **Kiểm tra bảng & thông số:** Chỉnh `Vật liệu`, `Dày (mm)`, `SL`, tick chọn khổ phôi, chỉnh `Mạch cắt`, `Lề bìa`, `Số bộ`.
4. **Xếp phôi & xuất:** Bấm **`XẾP PHÔI & ĐẾM TẤM`**, chỉnh tay nếu cần rồi bấm **`Xuất DXF`**.
5. **Biên dịch lại khi sửa code trong `src/`:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File build.ps1
   ```

---

## Cấu trúc dự án

- `src\` — mã nguồn C# (.NET Framework 4.x WinForms): `Program.cs`, `MainForm.cs`, `PreviewCanvas.cs`, `NestingEngine.cs`, `DxfParser.cs`, `DwgConverter.cs`, `DxfWriter.cs`, `Models.cs`.
- `assets\` — biểu tượng `xep_phoi.ico` (nhúng sẵn vào `XepPhoi.exe`).
- `tests\TestRunner.cs` — bộ 17 bài kiểm tra tự động.
- `XUAT DXF CAD\` — bộ macro SolidWorks (`Macro_Duc.bas`, `XUAT DXF DUC.swp`, `GopBanVe_CADian.lsp`) kết nối trực tiếp với `XepPhoi.exe`.
- `build.ps1` — script biên dịch ra `XepPhoi.exe`.

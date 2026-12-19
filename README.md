<h1 align="center">🧩 Xếp Phôi Đơn Giản (Auto Nesting 2D)</h1>

<p align="center">
  <img src="https://img.shields.io/badge/C%23-.NET%20Framework%204.x-512BD4?style=for-the-badge" alt="C# .NET Framework 4.x" />
  <img src="https://img.shields.io/badge/UI-WinForms-0078D4?style=for-the-badge" alt="WinForms" />
  <img src="https://img.shields.io/badge/CAD-DXF%20R12%20%2F%20DWG-2EA44F?style=for-the-badge" alt="DXF R12 and DWG" />
  <img src="https://img.shields.io/badge/Nesting-True--Shape%202D-7B61FF?style=for-the-badge" alt="True-Shape 2D Nesting" />
  <img src="https://img.shields.io/badge/Portable-Single%20EXE-FF8C00?style=for-the-badge" alt="Portable Single EXE" />
</p>

<p align="center">
  <a href="#-tổng-quan">🎯 Tổng quan</a> •
  <a href="#-quy-trình-sử-dụng">🔄 Quy trình</a> •
  <a href="#-hướng-dẫn-sử-dụng-từng-bước">📸 Hướng dẫn từng bước</a> •
  <a href="#-tính-năng-nổi-bật">✨ Tính năng</a> •
  <a href="#-phím-tắt--thao-tác-trên-sơ-đồ-2d">🖱️ Thao tác & Phím tắt</a> •
  <a href="#-cấu-trúc-mã-nguồn">📁 Cấu trúc</a> •
  <a href="#-cài-đặt--biên-dịch">⚡ Biên dịch</a>
</p>

---

## 🎯 Tổng quan

**Xếp Phôi Đơn Giản (`XepPhoi.exe`)** là phần mềm Windows Desktop độc lập giúp xếp phôi tấm kim loại tự động (Auto Nesting 2D True-Shape) và hiển thị trực quan **một bộ (hoặc nhiều bộ) chi tiết cần dùng bao nhiêu tấm phôi theo từng Vật liệu + Độ dày**.

> [!IMPORTANT]
> Đây là **phần mềm xếp phôi đơn giản**, dùng chủ yếu để **đếm và tính toán số lượng tấm phôi cần dùng nhằm làm đề nghị cấp vật tư** — **không phải phần mềm xuất G-code / điều khiển máy cắt laser** (như CypCut, Lantek...).

> [!NOTE]
> Phần mềm được đóng gói thành **1 file `XepPhoi.exe` duy nhất** (đã nhúng sẵn icon `xep_phoi.ico`), chạy trực tiếp trên Windows 7/10/11 không cần cài đặt. Có thể copy riêng file `XepPhoi.exe` sang máy khác hoặc mở song song nhiều cửa sổ cùng lúc.

---

## 🔄 Quy trình sử dụng

```mermaid
%%{init: {'flowchart': {'wrappingWidth': 400}}}%%
flowchart TD
    A["1. Nạp DXF / DWG / Nhập tay"] --> B["2. Chỉnh Vật liệu, Dày, SL"]
    B --> C["3. Chọn khổ phôi & thông số"]
    C --> D["4. Bấm XẾP PHÔI & ĐẾM TẤM"]
    D --> E["5. Đếm số tấm & Xuất DXF"]
```

---

## 📸 Hướng dẫn sử dụng từng bước

### Bước 1: Nạp danh sách chi tiết (`.dxf` / `.dwg` / `.csv`)
- Mở **`XepPhoi.exe`**, bấm nút **`+ Thêm DXF/DWG`** (hoặc kéo thả trực tiếp file/thư mục vào bảng bên trái) để chọn các chi tiết cần tính phôi.
- Nếu tên thư mục cha có dạng `SS400 2` (tên vật liệu + độ dày), phần mềm tự động điền sẵn **Vật liệu** (`SS400`) và **Dày (mm)** (`2`) vào bảng.

![Bước 1: Chọn danh sách file chi tiết](image/screenshot_1797563982.png)

### Bước 2: Kiểm tra bảng thông số, xem trước hình dạng & chọn khổ phôi
- Kiểm tra và chỉnh sửa **Vật liệu**, **Dày (mm)**, **SL** trực tiếp trên bảng (có thể bôi đen nhiều ô rồi nhập số + **Enter**, hoặc **`Ctrl+C` / `Ctrl+V`** như Excel).
- Khung bên phải tự động hiển thị **xem trước toàn bộ hình dạng & lỗ cắt** của từng chi tiết theo từng nhóm vật liệu/độ dày để kiểm tra nhanh trước khi xếp.
- Ở mục **2. Khổ phôi & thông số cắt**, tick chọn 1 hoặc nhiều khổ phôi (`1220 x 2500`, `1250 x 2500`, `1500 x 3000` hoặc **`+ Thêm khổ`**), chỉnh **Mạch cắt**, **Lề bìa**, **Số bộ (`×SL`)** và **Bước xoay**.

![Bước 2: Xem trước chi tiết và chọn khổ phôi](image/screenshot_1797563945.png)

### Bước 3: Bấm `XẾP PHÔI & ĐẾM TẤM` & kiểm tra kết quả
- Bấm nút xanh **`XẾP PHÔI & ĐẾM TẤM`** — thanh tiêu đề phía trên báo ngay **Tổng số tấm phôi** theo từng nhóm (ví dụ `TỔNG CỘNG: 2 TẤM PHÔI (×2 bộ) | SS400 2mm: 2 tấm (2500×1220)`).
- Trên sơ đồ 2D bên phải có thể phóng to/thu nhỏ, quét chọn hoặc bấm chọn chi tiết để xoay/dời tay (hoặc kéo chuyển thẳng sang tấm khác), dùng nút **`Đo (M)`** để đo kích thước thực tế, hoặc bấm **`Xuất DXF`** nếu cần lưu sơ đồ ra CAD.

![Bước 3: Kết quả xếp phôi và đếm số tấm](image/screenshot_1797564024.png)

### Tính năng nâng cao: Tách nhiều chi tiết từ 1 bản vẽ tổng & Copy/Paste trực tiếp từ CAD
- Khi có 1 bản vẽ CAD chứa hàng chục/hàng trăm chi tiết phân theo nhiều khung vật liệu/độ dày (ví dụ `3 mm 5052`, `4 mm 5052`, `4 mm 5083`...), bạn có thể bấm **`Tách nhiều CT`** để nạp cả file, **hoặc quét chọn trực tiếp trong CADian / AutoCAD (`Ctrl + C`) rồi bấm `Ctrl + V` thẳng vào phần mềm** (xuất trực tiếp từ phiên CAD đang mở chỉ ~1 giây, không cần cài thêm LISP và giữ nguyên kích thước 1:1 theo CAD).
- Phần mềm tự động nối nét rời thành biên dạng kín (**không cần Join trước**), giữ lại đường chấn/marking, tự gộp đếm các chi tiết giống nhau (kể cả khi xoay góc khác nhau), nhận vật liệu/độ dày từ khung bao và phối hợp nhiều khổ phôi cho từng nhóm.
- **Tùy chọn lệnh `XP` ngay trên CAD (nạp 1 lần bằng `APPLOAD`):** đặt file `CAD_SendToXepPhoi.lsp` cùng thư mục với `XepPhoi.exe`, mở CADian / AutoCAD gõ `APPLOAD` → chọn `CAD_SendToXepPhoi.lsp` (thêm vào **Startup Suite** để tự nạp mỗi lần mở CAD). Sau đó chỉ cần quét chọn chi tiết trên bản vẽ rồi gõ **`XP`** là đẩy thẳng sang phần mềm. *(Lưu ý: dùng `Ctrl + C` → `Ctrl + V` thì **không cần** nạp file này.)*

![Bản vẽ CAD tổng gồm nhiều nhóm vật liệu và chi tiết](image/screenshot_1797580664.png)

![Kết quả tách và xếp phôi tự động nhiều nhóm vật liệu và nhiều khổ tôn](image/1797579177637_198104131933566501_5091050926662134333_bfc2962aeabc0153028f44efec87bcec.jpg)

---

## ✨ Tính năng nổi bật

- **Nạp & tách chi tiết linh hoạt:**
  - Kéo thả trực tiếp hoặc chọn file **`.dxf`**, **`.dwg`**, **danh sách `.csv`**, hoặc **cả thư mục** chứa bản vẽ.
  - **`Tách nhiều CT` & `Ctrl + C` / `Ctrl + V` từ CAD:** Copy trực tiếp vùng chi tiết từ CADian / AutoCAD dán thẳng vào phần mềm (lấy trực tiếp từ phiên CAD đang mở chỉ ~1 giây, không cần cài thêm LISP, tự dự phòng nếu CAD đang dở lệnh) hoặc tách cả bản vẽ tổng; tự nối nét rời thành biên dạng kín (**không cần Join trước**), tự nhận khung nhóm (`3 mm 5052`, `4 mm 5052`...), tự lọc layer đang tắt/chữ khung tên và tự gộp đếm số lượng chi tiết trùng nhau.
  - Hỗ trợ đọc biên dạng tự do (`LINE`, `ARC`, `CIRCLE`, `LWPOLYLINE`, `POLYLINE`, `SPLINE`), tự nhận diện **lỗ cắt bên trong** + **đường marking/chấn**, và **giữ nguyên tỉ lệ `1:1` đúng số hiển thị trong CAD** (không bị nhảy tỉ lệ 25.4× giữa các máy khác template hệ inch/mm).
  - Nút **`+ Nhập tay`**: thêm nhanh chi tiết hình chữ nhật khi chưa có file CAD.
  - File `.dwg` được chuyển đổi tự động qua **CADian / AutoCAD / ZWCAD đang mở**, **CADian (`Icad.exe`)**, hoặc **ODA File Converter**.
- **Chỉnh sửa bảng nhanh như Excel:**
  - Sửa trực tiếp `Tên chi tiết`, `Vật liệu`, `Dày (mm)`, `SL` (và `Dài`/`Rộng` cho chi tiết nhập tay).
  - Bôi đen nhiều ô cùng cột (`Vật liệu`, `Dày (mm)`, `SL`) rồi gõ giá trị mới nhấn **Enter** để áp dụng hàng loạt; menu chuột phải hỗ trợ **`Đổi hệ Inch → mm (×25.4)`** (chỉ cho phép đổi 1 lần cho mỗi dòng để tránh nhân nhầm 2 lần) và **`mm → Inch (÷25.4)`** (trả lại dòng đã đổi), hỗ trợ **`Ctrl + Z`**.
  - Hỗ trợ **`Ctrl + C` / `Ctrl + V`** sao chép/dán giữa các ô và **`Ctrl + Z` / `Ctrl + Y`** hoàn tác/làm lại.
- **Phân nhóm & Xem trước chi tiết:**
  - Tự động nhóm theo cấu trúc **`<Vật liệu> <Độ dày>mm`** (ví dụ `SS400 2mm`, `5052-H32 1.5mm`).
  - Nút **`Xem chi tiết` / `Xem sơ đồ phôi`** để xem trước hình dạng và kích thước từng chi tiết theo từng nhóm trước khi xếp.
- **Thuật toán xếp phôi True-Shape & chọn khổ thông minh:**
  - 3 khổ tiêu chuẩn mặc định (`1220 x 2500`, `1250 x 2500`, `1500 x 3000`); hỗ trợ **`+ Thêm khổ`** tùy chỉnh, **`Xóa khổ`** (`Delete`), và **tick chọn nhiều khổ** để phần mềm tự phối hợp chọn khổ lợi tôn nhất.
  - **Quy tắc chọn khổ theo nhóm:** Chỉ dùng khổ lớn khi nhóm có chi tiết quá khổ, hoặc click chuột phải/chỉnh quy tắc chọn khổ riêng cho từng nhóm vật liệu/độ dày.
  - Tùy chỉnh **Mạch cắt (mm)**, **Lề bìa (mm)**, **Số bộ (`×SL`)** và **Bước xoay** (`90°`, `45°`, `15°`, `5°`).
  - Tự **ghép cặp xoay `180°`** úp vào nhau (quét cả 4 hướng `+X/-X/+Y/-Y`), thử đa thứ tự MaxRects, chèn khe hở & lỗ rỗng bên trong chi tiết lớn, chạy luồng nền không treo giao diện.
- **Xuất DXF chuẩn AutoCAD R12 (`AC1009`):**
  - Xuất tỉ lệ `1:1` (mm) gồm khung phôi (`PHOI`), lề bìa (`LE_BIA`), biên dạng chi tiết (`CHI_TIET`), lỗ cắt (`LO`), **đường marking/chấn gốc (`MARKING` màu vàng)** và tiêu đề từng tấm (`TEXT`); tự căn khoảng cách hàng chống đè chữ và hỏi xác nhận nếu trùng tên file.

---

## 🖱️ Phím tắt & thao tác trên sơ đồ 2D

| Thao tác / Phím | Chức năng |
| :--- | :--- |
| **`Ctrl + V`** | Dán nhanh trực tiếp các chi tiết vừa copy (`Ctrl + C`) từ CADian / AutoCAD đang mở (không cần cài LISP) |
| **Kéo chuột trái (Trái → Phải)** | Quét chọn khung **xanh dương** (chọn chi tiết nằm trọn trong khung) |
| **Kéo chuột trái (Phải → Trái)** | Quét chọn khung **xanh lá nét đứt** (chọn cả chi tiết chạm khung) |
| **Bấm chọn rồi kéo chuột trái** | Kéo di chuyển 1 chi tiết hoặc cả cụm đang chọn, **kéo chuyển sang tấm khác** (có hút dính; giữ **`Alt`** để kéo tự do) |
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
│   ├── MainForm.cs             # Giao diện chính, bảng chi tiết, CSV/Folder import, Undo/Redo
│   ├── PreviewCanvas.cs        # Vẽ 2D, quét chọn CAD, đo kích thước, snap & va chạm
│   ├── NestingEngine.cs        # Thuật toán xếp phôi True-Shape & ghép cặp 180°
│   ├── DxfParser.cs            # Đọc & bóc tách biên dạng DXF
│   ├── DwgConverter.cs         # Chuyển đổi DWG qua CADian / AutoCAD / ODA
│   ├── DxfWriter.cs            # Xuất sơ đồ xếp phôi chuẩn DXF R12
│   └── Models.cs               # Mô hình hình học, chi tiết, tấm phôi
├── assets/
│   └── xep_phoi.ico            # Biểu tượng ứng dụng đa độ phân giải (16/32/48/256)
├── image/                      # Ảnh chụp màn hình hướng dẫn sử dụng
├── tests/
│   └── TestRunner.cs           # Bộ 29 bài kiểm tra tự động
├── build.ps1                   # Script biên dịch ra XepPhoi.exe
├── CAD_SendToXepPhoi.lsp       # (Tùy chọn) Lệnh XP trên CADian/AutoCAD (APPLOAD)
└── XepPhoi.exe                 # File chạy độc lập (portable)
```

---

## ⚡ Cài đặt & Biên dịch

1. **Chạy trực tiếp:** Mở **`XepPhoi.exe`**.
2. **Biên dịch lại sau khi sửa mã nguồn trong `src/`:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File build.ps1
   ```

> [!TIP]
> Không cần cài Visual Studio — `build.ps1` dùng sẵn trình biên dịch `csc.exe` của .NET Framework 4.x có sẵn trên Windows.

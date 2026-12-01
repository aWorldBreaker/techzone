# TechZone — Kịch bản bảo vệ và nghiệm thu

## Chuẩn bị bản chạy

Chạy các lệnh PowerShell từ thư mục gốc của TechZone. Đặt hai mật khẩu dành riêng cho tài khoản thử. Công cụ tạo SQLite mới và báo lỗi nếu đường dẫn đã có file.

```powershell
$env:DemoAccounts__AdminPassword = '<mat-khau-admin-demo>'
$env:DemoAccounts__CustomerPassword = '<mat-khau-khach-demo>'
$env:DemoAccounts__Enabled = 'true'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:PcBuilder__DemoCatalog = 'true'
$env:Logging__LogLevel__Default = 'Warning'
$tzDemoDir = Join-Path (Get-Location) 'artifacts/do-an/trinh-dien'
$tzDemoDb = Join-Path $tzDemoDir 'demo.db'
$tzLoadDb = Join-Path $tzDemoDir 'load.db'

dotnet run --project TechZone.Tests.Runner -c Release -- do-an seed $tzDemoDb demo
dotnet run --project TechZone.Tests.Runner -c Release -- do-an seed $tzLoadDb load
node scripts/import-demo-catalog.mjs $tzDemoDb

$env:ConnectionStrings__DefaultConnection = "Data Source=$tzDemoDb"
dotnet run --project TechZone.csproj -c Release --no-launch-profile --urls http://127.0.0.1:5881
```

Tài khoản mặc định là `khach@techzone.vn` và `admin@techzone.vn`. Có thể đặt `DemoAccounts__CustomerEmail` và `DemoAccounts__AdminEmail` trước khi tạo dữ liệu. Dùng cùng cấu hình tài khoản khi khởi động app.

Lệnh `import-demo-catalog.mjs` dùng Node.js 24 để mở rộng danh mục demo. Lần đầu lệnh tải ảnh từ CDN của hãng vào `wwwroot/images/catalog-demo/`. Có thể chạy lại trên cùng file SQLite. Mỗi mẫu có đường dẫn tới nguồn thông số trong [danh mục crawl](../scripts/demo-catalog.json). Giá và tồn kho dùng để trình diễn. Ảnh hãng được lưu cục bộ cho bản demo.

Danh mục **Nghe nhạc** có thêm Sony WH-CH720N. Tồn kho là dữ liệu demo. Ảnh sản phẩm lấy từ [Sony Store Việt Nam](https://partners.sony.com.vn/products/wh-ch720n) và thông số pin lấy từ [Sony Support](https://www.sony.com.vn/electronics/support/wireless-headphones-bluetooth-headphones/wh-ch720n/specifications).

Danh mục **Linh kiện PC** có cặp SSD 980 PRO và 990 PRO 1 TB. Giá và tồn kho của 990 PRO dùng cho bản demo. Thông số có nhãn trong trường **Thông số khác** được đối chiếu theo từng dòng khi nhập theo dạng `Tên: Giá trị` và ngăn cách bằng dấu phẩy kèm khoảng trắng. [Samsung 980 PRO](https://download.semiconductor.samsung.com/resources/data-sheet/Samsung-NVMe-SSD-980-PRO-Data-Sheet_Rev.2.1_230509_10129500052824.pdf) · [Samsung 990 PRO](https://www.samsung.com/vn/memory-storage/nvme-ssd/990-pro-1tb-nvme-pcie-gen-4-mz-v9p1t0bw/)

## Kịch bản bảo vệ

1. Đăng nhập khách. Chọn **Chụp ảnh** và **25 triệu** trên trang chủ. Thêm Xiaomi 15 5G và Samsung Galaxy A55 5G vào so sánh. Hàng camera, màn hình và pin ở đầu phần cấu hình.
2. Mở Xiaomi và chọn **Đen / 512GB**. Đối chiếu bộ nhớ trên ảnh và trong bảng thông số. Thêm vào giỏ, áp dụng `TECHZONE500` rồi đặt **COD**. Ghi lại mã đơn và tổng ở xác nhận đơn. Trên mobile, tổng và phiên bản hiện ở đầu checkout.
3. Đăng nhập Admin. Mở **Đơn chờ xử lý**, tìm đúng mã đơn và lần lượt xác nhận, đóng gói, bàn giao vận chuyển, ghi nhận đã giao và ghi nhận đã thu COD.
4. Trở lại tài khoản khách. Mở đơn đã giao, xem đường vào bảo hành, rồi gửi một yêu cầu đổi trả cho đúng dòng 512 GB. Admin duyệt và chuyển yêu cầu sang **Hoàn thành**. Khách mở yêu cầu để đối chiếu lại ảnh, phiên bản và tiến độ.
5. Mở **Linh kiện PC → Ráp PC 3D**. Chọn **GPU vướng tản trước**, mở điểm vướng 20 mm rồi đổi sang RTX 4060. Kiểm tra SKU, giá và tồn kho trong bảng linh kiện, thêm cả tám món vào giỏ và đặt một đơn COD giả lập. Kiểm tra màn hình **Đặt hàng thành công**. [Kịch bản Ráp PC 3D](rap-pc-3d.md)

Lần nghiệm thu đã chạy trọn vòng với **đơn #4** và **yêu cầu #2**. Tổng thanh toán trên giỏ, checkout, đơn khách và Admin khớp **15.170.200đ**. Sau khi thu COD và duyệt đổi trả, Admin báo một khoản hoàn giả lập cùng số tiền.

## Kiểm tra hồi quy

- Build Release thành công với 0 cảnh báo. Bộ `TechZone.Tests` đạt **293/293**, lưu trong `tests/TechZone-Release.trx`. Các ca chính gồm voucher hết hạn giữa GET và POST, giữ dữ liệu giao hàng khi báo lỗi, POST lại dùng cùng khóa đặt hàng, và năm phiên tranh đúng một sản phẩm cuối.
- Kiểm tra migration trên SQLite mới và bản sao database cũ. RAM và dung lượng của biến thể là các cột tùy chọn. Bảo hành cũ được nối vào dòng đơn khi chỉ có đúng một dòng khớp sản phẩm.
- Ma trận trình duyệt ghi **110 lượt** trên 11 màn, ở 320, 390, 768, 1024 và 1440 CSS px với cả giao diện sáng và tối. Có thêm 24 lượt kiểm tra trang xem nhanh, kho, voucher và duyệt nội dung. Kết quả lưu trong `layout-results.json` và `layout-admin-final.json`. Tại 390 px, tổng thanh toán nằm khoảng 334 px từ đầu viewport.

```powershell
dotnet build TechZone.Tests.Runner/TechZone.Tests.Runner.csproj -c Release -warnaserror
dotnet test TechZone.Tests/TechZone.Tests.csproj -c Release --no-build
```

## Đo tải

Chạy app Release thứ hai với `ConnectionStrings__DefaultConnection` trỏ vào `load.db` và địa chỉ `http://127.0.0.1:5882`. Trong terminal đo, đặt lại thông tin tài khoản Admin dùng khi tạo bộ dữ liệu.

```powershell
dotnet run --project TechZone.Tests.Runner -c Release -- do-an load http://127.0.0.1:5882
```

Máy đo là Windows 11 Pro, Intel Core i3-10100F với 4 nhân, 8 luồng và 15,9 GiB RAM. Bộ SQLite chứa **300 sản phẩm, 2.000 đơn**. Sau khi làm nóng, chạy 20 phiên HTTP trong 180 giây, chia đều cho bốn màn. Thời gian gồm nhận toàn bộ phản hồi HTML.

| Màn | HTTP 200 | p95 | 5xx |
|---|---:|---:|---:|
| Danh mục lọc và sắp theo giá | 19.150 | 89,7 ms | 0 |
| Chi tiết Xiaomi 15 5G | 16.241 | 104,5 ms | 0 |
| Dashboard | 15.266 | 108,3 ms | 0 |
| Hàng đợi đơn chờ xử lý | 22.352 | 74,9 ms | 0 |

Cả bốn tuyến đạt ngưỡng 500 ms và không có lỗi HTTP trong 73.009 phản hồi. Đây là kết quả đọc HTML trên một máy demo. Số đo của bản Release cuối nằm trong `load-final.txt`.

## Hồ sơ nghiệm thu

Thư mục lần chạy trong `artifacts/do-an/` chứa `demo.db` ban đầu, `review.db` đã chạy kịch bản, `load.db`, kết quả đo và ảnh. Các cặp ảnh chính nằm trong `before/` và `after/` với tên bắt đầu bằng `01` cho trang chủ, `04b` cho biến thể và `06b` cho checkout mobile.

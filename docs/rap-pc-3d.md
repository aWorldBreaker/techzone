# Ráp PC 3D

## Chạy bản trình diễn

Chạy từ thư mục `techzone`. Lệnh dưới đây chạy ứng dụng và tạo một SQLite riêng trong thư mục tạm.

```powershell
$pcDemoDb = Join-Path $env:TEMP ('techzone-pc-demo-' + [guid]::NewGuid().ToString('N') + '.db')
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__DefaultConnection = "Data Source=$pcDemoDb"
$env:PcBuilder__DemoCatalog = 'true'
dotnet run --no-launch-profile --urls http://127.0.0.1:5897
```

Mở `/rap-pc` từ **Linh kiện PC** hoặc **Mua theo nhu cầu**. [Danh mục trình diễn](../Data/PcBuilder/catalog.demo.json) ghi đúng mã hãng và nguồn thông số cho 11 linh kiện. Giá, tồn kho, BIOS 1.21 trong cấu hình mẫu và đơn hàng dùng để trình diễn.

Khi [catalog đồ án](do-an.md) đã có SKU đơn RTX 4060 hoặc SSD 980 PRO, bàn ráp dùng lại đúng bản ghi để giá và tồn kho khớp trang sản phẩm. Linh kiện còn thiếu được thêm vào SQLite demo khi khởi động.

## Trình diễn từ bàn ráp đến đặt hàng

1. Chọn **GPU vướng tản trước**. Card Sapphire dài 320 mm vượt giới hạn 300 mm mà Fractal công bố cho North với radiator trước 360 mm. Mô hình tô đỏ vùng vượt 20 mm và giỏ chưa nhận cấu hình này. [Bảng thông số North](https://assets.fractal-design.com/files/uxzbxy2o/production/23a01a08f4b1cecd7b3efda20f85d8dcee09d891.pdf) · [Thông số Sapphire](https://www.sapphiretech.com/en/consumer/nitro-radeon-rx-7800-xt-16g-gddr6)
2. Chọn **Xem chỗ vướng**, rồi đổi sang ASUS Dual RTX 4060 dài 227,2 mm. Cảnh báo biến mất và khoảng hở theo giới hạn công bố là 72,8 mm. Trên mobile, dùng **Xem cấu hình** ở thanh dưới để xem đủ SKU và giá trước khi mua. [Thông số ASUS](https://www.asus.com/motherboards-components/graphics-cards/dual/dual-rtx4060-o8g/techspec/)
3. Chọn **Thêm cả bộ vào giỏ**. Kiểm tra tám dòng linh kiện và tổng tiền, mở thanh toán, điền thông tin người nhận mẫu rồi chọn COD và **Đặt hàng**. Trang xác nhận hiện mã đơn và tám linh kiện. Sau khi đặt, giỏ được xóa và tồn kho demo giảm theo số lượng đã mua.

**Pop Mini tản khí** là cấu hình mẫu thứ hai. Card Sapphire dài 320 mm còn 45 mm theo giới hạn 365 mm của case, còn Hyper 212 Black cao 152 mm trong khoảng cho phép 170 mm. Có thể đặt COD bằng cùng luồng. [Thông số Pop Mini Air](https://www.fractal-design.com/products/cases/pop-series/pop-mini-air/pop-mini-air-rgb-black-tg-clear-tint/) · [Thông số Hyper 212 Black](https://sfcc.coolermaster.com/en-us/products/RR-S4KK-25SN-R1.html)

## Thiết lập môi trường bán hàng

1. Dùng [hồ sơ mẫu](../Data/PcBuilder/catalog.demo.json) để lập manifest bên ngoài kho mã. Ghi `sku` đúng mã hãng và gắn từng `code` với `productId` và `variantId` đang bán trong danh mục `linh-kien-pc`. Nếu sản phẩm có phiên bản, chọn đúng phiên bản đã đo. Giá lấy từ giỏ hàng TechZone và tồn kho lấy từ `Product.TonKho`. Các SKU có tồn kho riêng cần dòng sản phẩm riêng.
2. Đối chiếu tài liệu hãng và ghi lại BIOS thực tế, vị trí radiator, khoảng hở, đầu nguồn và SKU trong biên bản ráp thử. Với GPU có dây nguồn rời, chỉ đặt `presets[].gpuPowerCableFits` là `true` khi đã thử đóng tấm hông với đầu cắm gắn hết và dây đủ khoảng hở. Ghi mã biên bản ở `presets[].assemblyRecord` để đối chiếu khi thay phiên bản linh kiện.
3. Đặt `PcBuilder__Manifest` trỏ đến manifest đã duyệt rồi khởi động lại. Ứng dụng kiểm tra liên kết danh mục, phiên bản, mô hình và tính tương thích khi đọc hồ sơ. Nút mua cả bộ chỉ mở cho tổ hợp trùng cấu hình đã có biên bản. Giá và lượng hàng được kiểm lại khi thêm vào giỏ và khi đặt đơn.

Trước khi bật tính năng, có thể chạy kiểm tra từ thư mục gốc `techzone`. Lệnh dùng cùng bộ kiểm tra với ứng dụng và mở SQLite ở chế độ chỉ đọc.

```powershell
dotnet run --project TechZone.Tests.Runner -c Release -- do-an check-pc '<manifest>' '<database SQLite>'
```

`PcBuilder__DemoCatalog` chỉ có hiệu lực trong Development. Môi trường bán hàng cần chạy một tiến trình TechZone với cấu hình session hiện tại để đồng bộ các lần thêm giỏ cùng lúc.

Cấu hình demo dùng giới hạn 300 mm trong bảng thông số của case North. Khi mở bán, đo lại chiều dài còn trống với đúng cụm radiator, quạt và vị trí lắp của cấu hình. [Bảng thông số North](https://assets.fractal-design.com/files/uxzbxy2o/production/23a01a08f4b1cecd7b3efda20f85d8dcee09d891.pdf) · [Hướng dẫn lắp GPU của Fractal](https://support.fractal-design.com/support/solutions/articles/4000189454-north-gpu-compatibility)

ARCTIC xác nhận bơm Liquid Freezer III lắp được trên đúng mainboard ASRock B650M Pro RS. Ghi nhận riêng khoảng hở radiator và dây nguồn GPU khi ráp thử với case North. [Danh sách mainboard tương thích của ARCTIC](https://support.arctic.de/lf3-compatibility)

## Mô hình 3D

Các mô hình là bản dựng từ số đo. Mỗi tệp case chứa các điểm gắn linh kiện, tấm hông và nhóm quạt trước. Dùng Blender để xuất lại các tệp GLB và ảnh WebP từ mã nguồn.

```powershell
blender --background --python scripts/build-pc-models.py
```

Three.js và giấy phép MIT nằm trong `wwwroot/lib/three`. Khi trình duyệt thiếu WebGL hoặc thiếu JavaScript, trang vẫn có ảnh, số đo và biểu mẫu kiểm tra phía máy chủ.

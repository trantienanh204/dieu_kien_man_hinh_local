# NexLink Studio — Phone ↔ Laptop Hub

Ứng dụng kết nối màn hình, điều khiển và chia sẻ dữ liệu hai chiều giữa **Điện thoại (iOS / Android)** và **Laptop Windows** — không cần cài đặt thêm Node.js, Python hay runtime ngoài.

## Tính năng chính
1. **Laptop → Phone (Remote Screen & Second Screen)**: Chiếu màn hình Laptop lên điện thoại thời gian thực, hỗ trợ nhiều màn hình, chạm cảm ứng để click/double-click/chuột phải (nhấn giữ)/kéo thả/cuộn 2 ngón và bàn phím ảo.
2. **Phone → Laptop Stage**: Truyền Camera (trước/sau) hoặc chia sẻ màn hình điện thoại (Android Chrome) lên Dashboard Laptop qua WebSocket, có nút chụp ảnh lưu thẳng về Laptop (`bin/data/ReceivedFiles/`).
3. **Precision Trackpad & Wireless Keyboard**: Biến điện thoại thành touchpad đa điểm + bàn phím không dây cho Laptop.
4. **Neon Stream Deck**: Bảng phím tắt/Macro một chạm (Media Play/Pause, Next/Prev, Âm lượng, Chụp màn hình, Show Desktop, Task View, Alt+Tab, Copy/Paste/Undo, Khóa máy).
5. **AirDrop File Hub (2 chiều)**: Gửi ảnh/video/tài liệu từ điện thoại sang Laptop và chia sẻ file từ Laptop cho điện thoại tải 1 chạm.
6. **Universal Clipboard Sync**: Đồng bộ clipboard văn bản 2 chiều tức thì.
7. **Android Native USB / Wi-Fi Bridge (`adb` + `scrcpy`)**: Tự nhận diện `adb.exe` và `scrcpy.exe` (trong `PATH` hoặc đặt tại `bin/tools/`) để mirror & điều khiển điện thoại Android ở mức native 60fps.
8. **PIN, QR và HTTPS LAN** cho phép ghép đôi với quyền điều khiển hoặc chỉ xem. Bật HTTPS LAN để dùng camera nếu trình duyệt hỗ trợ.

## Cách chạy nhanh
- Mở `start.bat` hoặc lối tắt **NexLink Studio** trên Desktop. Cả hai cùng chạy `bin\NexLink.exe`. Khi thiếu tệp này, `start.bat` gọi `build.bat`.
- Một thư mục cài đặt chạy một phiên. Khi mở lại, NexLink dùng cổng của phiên đang chạy. Kiểm tra **v2026.12.22.3** cạnh tên ứng dụng.
- Nếu không quét được mã, mở **Kiểm tra kết nối** dưới mã QR rồi chọn **Kiểm tra lại**. Độ trễ là thời gian khứ hồi. Mốc 80 và 180 ms phân biệt Tốt, Khá và Chậm. FPS trên điện thoại đếm khung đã vẽ trong giây vừa qua, có thể về 0 khi ảnh tĩnh. NexLink tự giảm độ nét khi gửi chậm rồi phục hồi dần.
- Cập nhật cục bộ bằng cách thoát hẳn và chạy `build.bat`. Bản EXE trước được giữ ở `bin\NexLink.previous`. Thoát hẳn và chạy `rollback.bat` để khôi phục một lần rồi mở lại bằng `start.bat`. Dữ liệu và cài đặt giữ nguyên.
- Trên PC, chọn **Xem laptop trên điện thoại**, **Chiếu điện thoại lên laptop** hoặc **Gửi tệp**. Kết nối cùng Wi-Fi và quét QR. Với mục **Chỉ xem**, hãy quét lại QR hoặc nhập PIN Xem khi tải lại trang. Kiểm tra mã phiên trên hai máy trước khi ngắt một thiết bị.
- Tab và Enter mở mã QR lớn hoặc trình chọn tệp. Esc đóng mã QR lớn. Chế độ **Nâng cao** trên PC và mục **Thêm** trên điện thoại chứa các công cụ khác. Khi dùng USB, cần chọn đúng thiết bị và chuyển tiếp đủ cổng trước khi quét QR.

## Đóng cửa sổ hoặc thoát ứng dụng
- Nút **×** đóng cửa sổ điều khiển. NexLink vẫn chạy nền và giữ kết nối. Bấm đúp biểu tượng NexLink ở khay hệ thống để mở lại.
- Để dừng ứng dụng, mở **Cài đặt → Thoát hẳn NexLink** trên máy tính rồi xác nhận. Bạn cũng có thể chọn **Thoát hẳn NexLink** ở menu khay hệ thống. Hãy lưu thay đổi và đợi gửi tệp xong trước khi thoát.
- Nếu trình duyệt giữ lại trang **NexLink đã thoát**, bạn có thể đóng trang đó.

## Dùng laser khi trình chiếu
Quét QR **Điều khiển** của bản mới. Trên điện thoại, chọn **Thêm → Vẽ, laser & slide → Bật laser**. Giữ ngón tay trên ô lưới để hiện chấm đỏ, rê để di chuyển và nhấc tay để ẩn. Laser bám theo vùng đang chiếu trên laptop. Khi đổi người chỉ, người vừa chạm hoặc rê gần nhất điều khiển chấm đỏ.
- Chọn **Trình chiếu** để bật laser và chuyển slide. Chọn cửa sổ trình chiếu trên laptop trước khi dùng vì phím Page Up và Page Down tác động lên cửa sổ đang hoạt động. Ghi chú chỉ ở trang điện thoại và được xóa khi ngắt phiên hoặc chuyển sang chỉ xem.
- Vào **Thêm → Sắp xếp thanh công cụ** để đổi bốn nút chính. Chọn **Mặc định → Áp dụng** để đặt lại.

## Dữ liệu và quyền riêng tư
- Bản cài mới tắt Replay và đồng bộ ảnh Android. Bản nâng cấp giữ lựa chọn đã lưu. Mở **Quyền riêng tư** để chọn riêng từng mục. Replay dùng bộ nhớ tạm, thời lượng lưu được phụ thuộc số khung hình sẵn có.
- **Ngừng chia sẻ** giữ tệp trong `UnsharedFiles` bên cạnh thư mục chia sẻ. **Xóa** xóa vĩnh viễn bản lưu sau khi xác nhận. Lịch sử gửi và bản nháp bộ nhớ tạm nằm trong phiên. Nếu tải lại trang, chọn lại cùng tệp để nối tiếp khi trình duyệt và máy chủ còn giữ thông tin phiên gửi.

## Tùy chọn dòng lệnh
- `--port=9876`: Đổi cổng HTTP (HTTPS sẽ chạy ở `port + 1`).
- `--pin=1234`: Cố định mã PIN 4 số.
- `--no-browser`: Không tự mở trình duyệt Dashboard.
- `--no-tray`: Chạy ở chế độ console (hữu ích khi test/debug).

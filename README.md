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
8. **Bảo mật PIN 4 số + QR Pairing + Tùy chọn HTTPS LAN**: Quét QR trên Dashboard để kết nối ngay; có thể bật HTTPS LAN (`port 9877`) để trình duyệt điện thoại dùng Camera / Screen Share qua Wi-Fi.

## Cách chạy nhanh
- Chạy `start.bat` (hoặc biên dịch lại bằng `build.bat` rồi mở `bin\NexLink.exe`).
- Mở Dashboard trên Laptop (tự mở bằng Edge App Mode tại `http://127.0.0.1:9876/desktop`), quét mã QR bằng điện thoại cùng mạng Wi-Fi!

## Tùy chọn dòng lệnh
- `--port=9876`: Đổi cổng HTTP (HTTPS sẽ chạy ở `port + 1`).
- `--pin=1234`: Cố định mã PIN 4 số.
- `--no-browser`: Không tự mở trình duyệt Dashboard.
- `--no-tray`: Chạy ở chế độ console (hữu ích khi test/debug).

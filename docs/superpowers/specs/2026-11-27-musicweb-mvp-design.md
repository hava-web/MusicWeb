# MusicWeb MVP — Thiết kế

Ngày: 2026-11-27
Trạng thái: Bản nháp, chờ người dùng duyệt

## 1. Mục đích

Xây dựng một web nghe nhạc cho người nghe. Khách có thể duyệt và nghe thử. Người dùng đăng nhập để có thư viện và playlist, và nghe đầy đủ.

Mục tiêu của MVP là kiểm chứng hai điều: (a) mô hình khách/người dùng hoạt động trơn tru, và (b) luồng xác thực (email/mật khẩu và Google) hoạt động đúng.

Nguồn thiết kế giao diện: `/Users/mac/Downloads/stitch_spotify_music_streaming_web_app` (5 màn hình, hệ thiết kế "Cadence"). Đây là mockup, không phải đặc tả đầy đủ.

## 2. Mục tiêu và ngoài mục tiêu

**Mục tiêu (trong MVP):**
- Duyệt trang chủ, tìm kiếm, trang nghệ sĩ, trang album, không cần đăng nhập.
- Nghe thử 30 giây mỗi bài cho khách; sau 30 giây phát dừng và hiện lời mời đăng nhập.
- Đăng ký và đăng nhập bằng email/mật khẩu (có xác minh email và quên mật khẩu).
- Đăng nhập bằng Google (OAuth 2.0 / OpenID Connect).
- Thư viện cá nhân: lưu bài hát, album, nghệ sĩ; mục "Liked Songs".
- Playlist: tạo, đổi tên, xóa, thêm/bớt bài hát.
- Theo dõi nghệ sĩ.
- Nghe đầy đủ cho người đã đăng nhập.
- Trang quản trị để tải nhạc, tạo nghệ sĩ, album và bài hát.
- Phát nhạc: play/pause, next/previous, hàng đợi (Up Next), thanh tiến trình, âm lượng.

**Ngoài mục tiêu (hoãn lại):**
- Friend Activity và mọi tính năng xã hội.
- Tải offline và quản lý giấy phép khi tải về.
- Âm thanh Lossless 24-bit.
- AirPlay và chọn thiết bị phát.
- Cá nhân hóa: Daily Mix, Discover Weekly, "Made for you". Trang chủ chỉ hiện danh sách do quản trị viên chọn.
- Lời bài hát đồng bộ (Synced Lyrics).
- Lịch lưu diễn của nghệ sĩ.
- Thanh toán, gói đăng ký trả phí.
- Quảng cáo.
- Nhiều vai trò quản trị (chỉ có một quản trị viên).
- Đăng nhập nhiều tài khoản cùng lúc trên một thiết bị.

## 3. Ràng buộc

- Frontend: React 18.
- Backend: .NET 10.
- Âm thanh: người dùng tự tải nhạc có quyền sử dụng lên. Không dùng API nhạc bên thứ ba để phát lại.
- Dự án hiện không phải git repo.
- Giao diện: dark mode là mặc định, có light mode. Font: Wix Madefor Display (tiêu đề), Instrument Sans (nội dung), Source Code Pro (thời lượng). Màu nhấn: `#1DB954`. Chi tiết lấy từ `cadence_design_system.md`.
- Phải hoạt động trên màn hình điện thoại (bố cục ba cột trên desktop chuyển thành một cột).

## 4. Người dùng và vai trò

| Vai trò | Có thể làm |
|---|---|
| Khách | Duyệt, tìm kiếm, xem nghệ sĩ và album, nghe thử 30 giây |
| Người dùng đã đăng nhập | Mọi thứ của khách, cộng thêm nghe đầy đủ, thư viện, playlist, theo dõi nghệ sĩ |
| Quản trị viên | Mọi thứ của người dùng, cộng thêm trang quản trị (tải nhạc, quản lý nghệ sĩ, album, bài hát) |

Quản trị viên là một tài khoản duy nhất, được tạo qua lệnh seed đọc email và mật khẩu ban đầu từ biến môi trường. Tài khoản này có email đã xác minh sẵn và chỉ đăng nhập bằng mật khẩu. Không có giao diện đăng ký quản trị viên.

## 5. Xác thực

### 5.1 Đăng ký và đăng nhập bằng email/mật khẩu
- Đăng ký: email, mật khẩu, tên hiển thị. Mật khẩu tối thiểu 8 ký tự, băm bằng thuật toán mật khẩu chuyên dụng (Argon2id hoặc bcrypt qua ASP.NET Core Identity).
- Sau đăng ký, gửi email xác minh. Chưa xác minh thì không đăng nhập được.
- Quên mật khẩu: gửi liên kết đặt lại có hạn (60 phút), dùng một lần.
- Đăng nhập sai nhiều lần: khóa tạm thời hoặc giới hạn tốc độ (rate limit) theo IP và theo email.

### 5.2 Đăng nhập bằng Google
- OAuth 2.0 Authorization Code với PKCE, qua OpenID Connect.
- Server nhận ID token từ Google, kiểm tra chữ ký, `aud`, `iss`, `exp`. Không tự xử lý mật khẩu Google.
- Tài khoản Google được tạo khi lần đầu đăng nhập, với `auth_provider="google"` và `provider_subject=sub`. Chỉ chấp nhận email Google khi `email_verified=true`; nếu không, từ chối đăng nhập và yêu cầu xác minh email trên Google.

### 5.3 Tài khoản tách biệt (quyết định của người dùng)
- Mỗi tài khoản được định danh bởi cặp **(auth_provider, provider_subject)**: với tài khoản mật khẩu, `provider_subject` là email đã chuẩn hóa; với tài khoản Google, `provider_subject` là `sub` của Google (ổn định, không đổi khi đổi email). Một email có thể có tài khoản mật khẩu và tài khoản Google riêng, với thư viện và playlist riêng.
- Email Google được cập nhật mỗi lần đăng nhập. Nếu Google đổi email chính, tài khoản vẫn là một (vì `sub` không đổi).
- Khi đăng ký mà email đã có tài khoản (bất kể cách đăng nhập), giao diện hiện thông báo chung: "Không thể đăng ký với email này. Nếu bạn đã có tài khoản, hãy thử đăng nhập." Thông báo giống hệt nhau cho mọi trường hợp, để không lộ email nào đã đăng ký.
- Khi đăng nhập bằng mật khẩu sai, thông báo cũng chung: "Email hoặc mật khẩu không đúng." Không cho biết email có tồn tại hay không.
- Người dùng đăng nhập Google với email đã có tài khoản mật khẩu: tài khoản Google được tạo riêng (theo mục 5.3), không có thông báo nào về tài khoản cũ.
- Quên mật khẩu chỉ áp dụng cho tài khoản mật khẩu.

### 5.4 Phiên đăng nhập
- Sau khi đăng nhập, server cấp cookie `httpOnly`, `Secure`, `SameSite=Lax`, thời hạn 14 ngày trượt (sliding).
- Token không lưu trong localStorage.
- Đăng xuất xóa phiên phía server và xóa cookie.
- Chống CSRF cho các yêu cầu thay đổi dữ liệu (anti-forgery token).
- "Chuyển đổi tài khoản" = đăng xuất rồi đăng nhập lại. Không hỗ trợ nhiều phiên cùng lúc trên một trình duyệt.

### 5.5 Trạng thái khách
- Khách không có phiên đăng nhập. Mọi trang công khai đều truy cập được.
- Hàng đợi phát được giữ trong bộ nhớ trình duyệt (không lưu server). Khi khách đăng nhập, hàng đợi vẫn còn để tiếp tục nghe, nhưng không chuyển vào tài khoản.

## 6. Nghe thử và phát nhạc

### 6.1 Luồng phát
- Mỗi bài có hai file: bản đầy đủ và bản nghe thử 30 giây (cắt bằng FFmpeg khi tải lên).
- Client phát từ `GET /api/tracks/{id}/stream` (cùng origin, xác thực bằng cookie). Server kiểm tra quyền trên **mỗi** yêu cầu, kể cả yêu cầu range khi tua hoặc đệm: khách nhận luồng nghe thử 30 giây, người đã đăng nhập nhận luồng đầy đủ. Không lộ đường dẫn file gốc.
- Hai origin: production phục vụ React và API cùng domain qua reverse proxy; môi trường dev dùng proxy của Vite. Nhờ vậy cookie `SameSite=Lax` và anti-CSRF hoạt động như thiết kế, không cần CORS.
- Bộ đếm 30 giây phía client chỉ để hiện thông báo. Giới hạn thật nằm ở server (file nghe thử chỉ có 30 giây).
- Khi hết 30 giây, trình phát dừng, hiện modal "Đăng nhập để nghe tiếp". Hàng đợi được giữ.

### 6.2 Trình phát
- Thanh dưới cố định: bài hiện tại, play/pause, previous/next, thanh tiến trình, âm lượng, nút hàng đợi.
- Hàng đợi (Up Next): danh sách bài sắp phát, có thể thêm và xóa.
- Trên desktop có panel "Now Playing" bên phải (không có tab Friend Activity). Trên điện thoại, panel này ẩn vào màn hình toàn cảnh.
- Phát bằng thẻ `<audio>` của HTML5.

## 7. Các tính năng

### 7.1 Trang chủ
- Lời chào theo giờ (Good morning/afternoon/evening).
- Danh sách do quản trị viên chọn (ví dụ "Nổi bật", "Mới phát hành"). Dữ liệu lấy từ bảng `shelves` và `shelf_items`.
- Không cá nhân hóa.

### 7.2 Tìm kiếm và duyệt
- Ô tìm kiếm: tìm bài hát, album, nghệ sĩ theo tên. Dùng tìm kiếm chứa chuỗi (LIKE / ILIKE) trên PostgreSQL. Chưa cần full-text search.
- Lịch sử tìm kiếm: chỉ lưu trong trình duyệt (localStorage), tối đa 10 mục. Không đồng bộ lên server.
- Duyệt theo thể loại: danh sách thể loại do quản trị viên quản lý (một bài có một hoặc nhiều thể loại).

### 7.3 Nghệ sĩ
- Trang nghệ sĩ: tên, ảnh, mô tả, danh sách bài phổ biến (lấy theo số lượt nghe), discography.
- Nút "Theo dõi" (cần đăng nhập). Khách bấm sẽ được chuyển sang đăng nhập.
- Đánh dấu "đã xác minh" là trường do quản trị viên đặt. Không có quy trình xác minh.

### 7.4 Album
- Trang album: ảnh bìa, nghệ sĩ, năm, danh sách bài có thời lượng, nút phát/xáo trộn/thêm vào thư viện.
- Thời lượng hiển thị theo định dạng `M:SS` (font monospace, số tabular).

### 7.5 Thư viện
- Mục "Liked Songs": bài hát người dùng đã thích.
- Thư viện: album đã lưu, nghệ sĩ đã theo dõi, playlist của bạn.
- Yêu cầu đăng nhập.

### 7.6 Playlist
- Tạo, đổi tên, xóa playlist. Thêm và xóa bài, sắp xếp lại thứ tự bằng kéo thả.
- Giới hạn: tối đa 500 bài mỗi playlist, tối đa 200 playlist mỗi tài khoản.
- Playlist riêng tư. Không chia sẻ công khai trong MVP.
- Yêu cầu đăng nhập.

### 7.7 Trang quản trị
- Đăng nhập bằng tài khoản quản trị viên (cùng luồng đăng nhập, kiểm tra vai trò trên server).
- Tải nhạc: chọn file âm thanh (MP3 hoặc M4A, tối đa 50 MB), ảnh bìa, thông tin bài hát. Server xử lý và cắt bản nghe thử.
- Quản lý nghệ sĩ, album, bài hát, thể loại, shelf trang chủ.
- Xóa bài: xóa mềm (ẩn khỏi người dùng), file giữ lại 30 ngày rồi xóa cứng.

## 8. Mô hình dữ liệu (sơ bộ)

- `users`: id, email (không duy nhất), display_name, auth_provider (`password` | `google`), provider_subject, password_hash (nullable), email_verified_at, role. Ràng buộc duy nhất: (auth_provider, provider_subject).
- `sessions`: id, user_id, created_at, expires_at, revoked_at.
- `artists`, `albums`, `tracks` (có `album_id`, `artist_id`, `duration_ms`, `full_file_key`, `preview_file_key`, `plays_count`).
- `track_artists`: quan hệ nhiều-nhiều cho bài có nhiều nghệ sĩ.
- `genres`, `track_genres`.
- `playlists`, `playlist_tracks` (có `position`).
- `liked_tracks`, `saved_albums`, `followed_artists`.
- `shelves`, `shelf_items`.

Ràng buộc: email không phải khóa duy nhất. Khóa duy nhất là (auth_provider, provider_subject). Với nhóm `password`, email đã chuẩn hóa (chữ thường) cũng là duy nhất.

## 9. API (sơ bộ)

- `POST /api/auth/register`, `POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/auth/me`.
- `POST /api/auth/verify-email`, `POST /api/auth/forgot-password`, `POST /api/auth/reset-password`.
- `GET /api/auth/google/start`, `GET /api/auth/google/callback`.
- `GET /api/home`, `GET /api/search?q=`, `GET /api/artists/{id}`, `GET /api/albums/{id}`, `GET /api/tracks/{id}/stream`.
- `GET|POST|PUT|DELETE /api/me/library/...`, `GET|POST|PUT|DELETE /api/me/playlists/...`, `POST|DELETE /api/me/follows/{artistId}`.
- Quản trị: `/api/admin/...` (yêu cầu vai trò admin).

## 10. Xử lý lỗi và trạng thái trống

- Khách gọi API cần đăng nhập: trả 401, giao diện hiện modal đăng nhập.
- Nghe thử hết 30 giây: không phải lỗi, hiện modal đăng nhập.
- Tải nhạc thất bại (file sai định dạng, quá dung lượng): báo lỗi ngay tại trang quản trị.
- Trang trống (chưa có playlist, chưa có thư viện): hiện thông báo gợi ý, không hiện bảng trống.
- Mất kết nối khi đang phát: trình phát dừng, hiện thông báo, cho thử lại.

## 11. Kiểm thử

- Backend: unit test cho logic xác thực, kiểm tra quyền, sinh URL có chữ ký. Integration test cho API với PostgreSQL thật (Testcontainers).
- Frontend: test component chính (trình phát, modal đăng nhập). E2E test cho luồng: khách nghe thử → hết 30 giây → đăng nhập → nghe đầy đủ.
- Kiểm thử thủ công: luồng Google đăng nhập, xác minh email, quên mật khẩu.

## 12. Các lựa chọn đã cân nhắc

**Nguồn nhạc:**
- *Đã chọn:* quản trị viên tải nhạc có quyền sử dụng. Đơn giản, không phụ thuộc bên thứ ba, kiểm soát được bản quyền.
- *Không chọn:* API bên thứ ba. Điều khoản thường cấm phát lại trên ứng dụng khác, và phần nghe thử của một số API đã bị hạn chế.
- *Không chọn:* dữ liệu mẫu. Chỉ dùng để demo, không đủ để kiểm chứng luồng thật.

**Quản lý tài khoản Google trùng email:**
- *Đã chọn:* tài khoản riêng biệt. Đơn giản về kỹ thuật, người dùng được báo rõ khi trùng email.
- *Không chọn:* tự động gộp. Cần điều kiện xác minh email nghiêm ngặt, dễ gây lỗi khi chiếm tài khoản.
- *Không chọn:* hỏi xác nhận bằng mật khẩu. An toàn nhưng thêm bước cho người dùng.

**Phiên đăng nhập:**
- *Đã chọn:* cookie httpOnly do server quản lý, có thể thu hồi ngay.
- *Không chọn:* JWT trong localStorage. Dễ bị đánh cắp bằng XSS, khó thu hồi.

**Giới hạn nghe thử:**
- *Đã chọn:* 30 giây mỗi bài, giới hạn ở server bằng file riêng.
- *Không chọn:* bộ đếm phía client. Người dùng có thể lấy file đầy đủ qua công cụ phát triển.

## 13. Các quyết định mình tự chọn (cần người dùng kiểm tra)

1. Chỉ một quản trị viên, tạo qua cấu hình ban đầu.
2. Định dạng âm thanh tải lên: MP3 hoặc M4A, tối đa 50 MB. Nghe thử 30 giây được cắt khi tải lên.
3. Giới hạn playlist: 500 bài mỗi playlist, 200 playlist mỗi tài khoản.
4. Tìm kiếm dùng LIKE/ILIKE, chưa dùng full-text search.
5. Lịch sử tìm kiếm chỉ lưu trong trình duyệt.
6. Xóa bài là xóa mềm, file giữ 30 ngày.
7. Bỏ Synced Lyrics và lịch lưu diễn khỏi MVP.
8. Đăng nhập bị giới hạn tốc độ theo IP và theo email.
9. `plays_count` tăng khi người đã đăng nhập nghe được 30 giây đầu của bài. Lượt nghe thử của khách không được tính.
10. Xóa bài là xóa mềm: bài bị ẩn khỏi mọi nơi. Playlist giữ vị trí nhưng bỏ qua bài đã ẩn. Album và nghệ sĩ không xóa cứng khi còn bài, chỉ có thể ẩn.
11. Không có vai trò phụ, không có ca chia sẻ playlist, không có đồng bộ lịch sử tìm kiếm.

## 14. Những điều còn để người xây dựng quyết định

- Chọn thư viện giao diện cụ thể (có thể tự viết bằng Tailwind theo hệ Cadence).
- Dịch vụ gửi email (SMTP, SendGrid, hay dịch vụ khác) và cấu hình môi trường.
- Nơi lưu file nhạc (ổ đĩa server hay object storage).
- Chiến lược migration cơ sở dữ liệu.
- Cách triển khai (môi trường, CI/CD).

-- Dữ liệu demo cho server: nhập kho dụng cụ/vật liệu và tài khoản khách hàng cho bệnh nhân đã có hồ sơ.
-- Spec: docs/specs/DEMO-STOCK-AND-PATIENT-ACCOUNTS.vi.md. Chạy qua infrastructure/scripts/seed-demo-stock-accounts.ps1.
-- Một giao dịch; chỉ THÊM, không sửa/xóa dữ liệu đã có. Không đổi lược đồ.
-- Biến psql:
--   apply          1 = COMMIT; mặc định 0 = chạy thử, in số lượng rồi ROLLBACK
--   stock          1 = nhập kho (mặc định 1)
--   accounts       tổng số tài khoản khách do seed này tạo (đã có thì chỉ tạo phần còn thiếu; mặc định 0)
--   password_hash  hash ASP.NET Identity V3 của mật khẩu (bắt buộc khi accounts > 0 hoặc reset_passwords = 1; script tự tính)
--   reset_passwords 1 = đặt mật khẩu của MỌI tài khoản hiện có (nhân viên + khách) thành mật khẩu trên, mở khóa đăng nhập
--   show_accounts  1 = in mã BN, họ tên, tên đăng nhập của tài khoản mới (mặc định 1; workflow GitHub đặt 0 vì log công khai)
\set ON_ERROR_STOP on
\if :{?apply} \else \set apply 0 \endif
\if :{?stock} \else \set stock 1 \endif
\if :{?accounts} \else \set accounts 0 \endif
\if :{?password_hash} \else \set password_hash '' \endif
\if :{?reset_passwords} \else \set reset_passwords 0 \endif
\if :{?show_accounts} \else \set show_accounts 1 \endif
\pset footer off
BEGIN;
SELECT pg_advisory_xact_lock(6462362001) \g /dev/null
SELECT pg_advisory_xact_lock(6462362002) \g /dev/null
CREATE TEMP TABLE seed_opt ON COMMIT DROP AS
SELECT :'stock' = '1' AS stock, (:'accounts')::int AS accounts, :'password_hash'::text AS password_hash, :'reset_passwords' = '1' AS reset_passwords,
       (now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date AS today;
CREATE TEMP TABLE seed_log (pos serial, section text, action text, n bigint) ON COMMIT DROP;
DO $$
BEGIN
  IF (SELECT accounts FROM seed_opt) < 0 OR (SELECT accounts FROM seed_opt) > 200 THEN RAISE EXCEPTION 'accounts phải từ 0 đến 200.'; END IF;
  IF ((SELECT accounts FROM seed_opt) > 0 OR (SELECT reset_passwords FROM seed_opt)) AND (SELECT password_hash !~ '^AQAAAA[A-Za-z0-9+/=]{60,}$' FROM seed_opt) THEN
    RAISE EXCEPTION 'Thiếu hoặc sai password_hash (hash ASP.NET Identity V3).';
  END IF;
END $$;

-- ===== 1. Nhà cung cấp vật liệu (chỉ thêm theo mã, không trùng tên) =====
CREATE TEMP TABLE d_supplier (code text, name text, address text, phone text) ON COMMIT DROP;
INSERT INTO d_supplier VALUES
  ('NCC-01', 'Công ty Vật tư Nha khoa Minh An', 'Quận 10, TP. Hồ Chí Minh', '0281234501'),
  ('NCC-02', 'Công ty Thiết bị Y tế Phương Nam', 'Quận Bình Thạnh, TP. Hồ Chí Minh', '0281234502'),
  ('NCC-03', 'Công ty Dược phẩm - Vật tư Hòa Bình', 'Quận Đống Đa, Hà Nội', '0241234503');
WITH ins AS (
  INSERT INTO "CATALOG_PROVIDER" ("Id", "Code", "Name", "IsActive", "Version", "Type", "Address", "Phone", "Email")
  SELECT gen_random_uuid(), d.code, d.name, TRUE, 1, 'Supplier', d.address, d.phone, NULL
  FROM d_supplier d, seed_opt o
  WHERE o.stock
    AND NOT EXISTS (SELECT 1 FROM "CATALOG_PROVIDER" p WHERE upper(p."Code") = upper(d.code) OR upper(p."Name") = upper(d.name))
  RETURNING 1)
INSERT INTO seed_log (section, action, n) SELECT 'Nhà cung cấp vật liệu', 'thêm', count(*) FROM ins;

-- ===== 2. Nhập kho: 2 lô cho mỗi vật liệu đang dùng chưa có lần nhập nào =====
-- unit = đơn vị mua, factor = số đơn vị sử dụng trong 1 đơn vị mua, price = giá 1 đơn vị mua (VNĐ, tham khảo),
-- q1/q2 = số lượng lô cũ/lô mới, exp = hạn dùng tính từ ngày nhận (tháng), NULL = không hạn.
CREATE TEMP TABLE d_stock (name text, unit text, factor numeric, q1 numeric, q2 numeric, price bigint, exp int) ON COMMIT DROP;
INSERT INTO d_stock VALUES
  ('Chỉ khâu không tiêu', 'hộp', 12, 5, 3, 360000, 36),
  ('Chỉ khâu tiêu', 'hộp', 12, 5, 3, 600000, 36),
  ('Lưỡi dao mổ', 'hộp', 100, 1, 1, 250000, 60),
  ('Xốp cầm máu', 'hộp', 50, 2, 1, 750000, 36),
  ('Bay trám composite', 'cái', 1, 6, 2, 120000, NULL),
  ('Cây lấy cao răng tay', 'cái', 1, 6, 2, 180000, NULL),
  ('Cây nạy răng', 'cái', 1, 6, 2, 220000, NULL),
  ('Gương khám nha khoa', 'cái', 1, 20, 10, 45000, NULL),
  ('Kìm nhổ răng', 'cái', 1, 4, 2, 650000, NULL),
  ('Kẹp gắp nha khoa', 'cái', 1, 20, 10, 40000, NULL),
  ('Thám trâm', 'cái', 1, 20, 10, 35000, NULL),
  ('Kim bơm rửa ống tủy', 'hộp', 100, 2, 1, 300000, 60),
  ('Mũi khoan kim cương', 'vỉ', 10, 5, 3, 250000, NULL),
  ('Mũi khoan tay chậm', 'vỉ', 5, 4, 2, 300000, NULL),
  ('Trâm máy NiTi', 'vỉ', 6, 6, 4, 900000, NULL),
  ('Trâm nội nha tay K-file', 'vỉ', 6, 10, 5, 120000, NULL),
  ('Abutment Implant', 'cái', 1, 8, 4, 2500000, NULL),
  ('Trụ Implant', 'cái', 1, 10, 5, 6000000, 60),
  ('Trụ lành thương', 'cái', 1, 10, 5, 600000, 60),
  ('Alginate lấy dấu', 'gói', 454, 10, 5, 180000, 24),
  ('Silicone lấy dấu', 'bộ', 1, 6, 3, 1200000, 24),
  ('Vật liệu làm răng tạm', 'bộ', 1, 4, 2, 900000, 24),
  ('Xi măng gắn mão', 'bộ', 1, 5, 3, 850000, 24),
  ('Gel tê bề mặt', 'lọ', 30, 4, 2, 250000, 24),
  ('Kim tê nha khoa', 'hộp', 100, 5, 3, 280000, 60),
  ('Thuốc tê Lidocaine 2% (ống 1,8 mL)', 'hộp', 50, 6, 4, 650000, 24),
  ('Gel tẩy trắng tại ghế', 'bộ', 1, 5, 3, 1500000, 18),
  ('Gel tẩy trắng tại nhà', 'hộp', 4, 8, 4, 450000, 18),
  ('Bông cuộn nha khoa', 'túi', 500, 6, 3, 120000, 60),
  ('Dung dịch sát khuẩn dụng cụ', 'can', 5000, 4, 2, 950000, 24),
  ('Găng tay y tế', 'hộp', 100, 50, 30, 85000, 36),
  ('Khăn trải bệnh nhân', 'thùng', 500, 4, 2, 600000, 60),
  ('Khẩu trang y tế', 'hộp', 50, 40, 20, 35000, 36),
  ('Túi hấp tiệt trùng', 'hộp', 200, 6, 3, 280000, 60),
  ('Ống hút nước bọt', 'túi', 100, 20, 10, 60000, 60),
  ('Chốt sợi', 'hộp', 20, 4, 2, 1400000, 36),
  ('Côn giấy', 'hộp', 200, 6, 3, 120000, 60),
  ('Dung dịch NaOCl 3%', 'chai', 500, 10, 5, 120000, 24),
  ('Gutta-percha', 'hộp', 120, 6, 3, 150000, 48),
  ('Sealer nội nha', 'bộ', 1, 4, 2, 950000, 24),
  ('Axit etching', 'xi lanh', 3, 20, 10, 60000, 24),
  ('Composite thẩm mỹ', 'tuýp', 4, 30, 15, 320000, 36),
  ('Composite đặc', 'tuýp', 4, 20, 10, 250000, 36),
  ('Giấy cắn', 'hộp', 200, 6, 3, 150000, 60),
  ('Glass ionomer (GIC) viên nang', 'hộp', 50, 4, 2, 1600000, 24),
  ('Keo dán composite', 'lọ', 5, 8, 4, 850000, 24),
  ('Biodentine che tủy (viên nang)', 'hộp', 15, 3, 1, 3200000, 24),
  ('Calcium hydroxide đặt ống tủy', 'tuýp', 2, 15, 8, 140000, 24),
  ('Vecni fluor', 'hộp', 50, 4, 2, 1100000, 24),
  ('Chất chống ê buốt ngà', 'lọ', 5, 6, 3, 650000, 24),
  ('Đá đính răng', 'gói', 100, 3, 2, 400000, NULL),
  ('Đê cao su cách ly', 'hộp', 36, 6, 3, 280000, 36),
  ('Bột xương nhân tạo', 'lọ', 0.5, 20, 10, 2200000, 60),
  ('Màng collagen tự tiêu', 'miếng', 1, 15, 8, 1800000, 36),
  ('Chỉ co nướu', 'lọ', 244, 4, 2, 350000, 36),
  ('Khay lấy dấu', 'túi', 12, 4, 2, 300000, NULL),
  ('Sáp cắn', 'hộp', 20, 5, 3, 180000, 60),
  ('Gel bảo vệ nướu khi tẩy trắng', 'ống', 1, 15, 8, 150000, 18),
  ('Mắc cài kim loại', 'bộ', 1, 15, 8, 900000, NULL),
  ('Mắc cài sứ tự buộc', 'bộ', 1, 8, 4, 3500000, NULL),
  ('Dây cung NiTi', 'gói', 10, 10, 5, 250000, NULL),
  ('Thun buộc chỉnh nha', 'gói', 1000, 4, 2, 120000, 24),
  ('Minivis chỉnh nha', 'cái', 1, 20, 10, 450000, 60);

CREATE TEMP TABLE seed_supplier ON COMMIT DROP AS
SELECT "Id", row_number() OVER (ORDER BY "Code") - 1 AS rn FROM "CATALOG_PROVIDER" WHERE "IsActive" AND "Type" IN ('Supplier', 'Both');
CREATE TEMP TABLE seed_material ON COMMIT DROP AS
SELECT m."Id" AS material_id, d.*, row_number() OVER (ORDER BY c."Name", m."Name") AS rn
FROM d_stock d
JOIN "MATERIAL_CATALOG_ITEM" m ON NOT m."IsDeleted" AND upper(m."Name") = upper(d.name)
JOIN "MATERIAL_CATEGORY" c ON c."Id" = m."CategoryId" AND NOT c."IsDeleted"
WHERE (SELECT stock FROM seed_opt)
  AND NOT EXISTS (SELECT 1 FROM "MATERIAL_PURCHASE" p WHERE p."MaterialId" = m."Id" AND NOT p."IsDeleted");
-- lot 1: nhập 75 ngày trước, đã nhận, đã trả đủ; lot 2: nhập 12 ngày trước, đã nhận, trả 0 / một nửa / đủ luân phiên.
CREATE TEMP TABLE seed_lot ON COMMIT DROP AS
SELECT s.material_id, s.unit, s.factor, s.price, s.exp, s.rn, l.lot,
       CASE l.lot WHEN 1 THEN s.q1 ELSE s.q2 END AS qty,
       o.today - CASE l.lot WHEN 1 THEN 75 ELSE 12 END + (s.rn % 5)::int AS entered,
       o.today - CASE l.lot WHEN 1 THEN 73 ELSE 10 END + (s.rn % 5)::int AS received
FROM seed_material s CROSS JOIN (VALUES (1), (2)) l(lot) CROSS JOIN seed_opt o;
WITH ins AS (
  INSERT INTO "MATERIAL_PURCHASE" ("Id", "MaterialId", "SupplierId", "LotNumber", "EnteredOn", "ReceivedOn", "ExpiresOn",
    "Quantity", "Unit", "ConversionFactor", "UsageQuantity", "UnitPriceVnd", "TotalVnd", "PaidVnd", "Version", "IsDeleted", "CreatedAt")
  SELECT gen_random_uuid(), l.material_id,
         (SELECT "Id" FROM seed_supplier sp WHERE sp.rn = (l.rn + l.lot) % greatest((SELECT count(*) FROM seed_supplier), 1)),
         'L' || to_char(l.entered, 'YYMMDD') || '-' || lpad(l.rn::text, 3, '0'),
         l.entered, l.received,
         CASE WHEN l.exp IS NULL THEN NULL ELSE (l.received + make_interval(months => l.exp))::date END,
         l.qty, l.unit, l.factor, round(l.qty * l.factor, 3), l.price, round(l.qty * l.price)::bigint,
         CASE WHEN l.lot = 1 OR l.rn % 3 = 0 THEN round(l.qty * l.price)::bigint
              WHEN l.rn % 3 = 1 THEN 0
              ELSE (round(l.qty * l.price)::bigint / 2) END,
         1, FALSE, (l.entered + time '09:00') AT TIME ZONE 'Asia/Ho_Chi_Minh'
  FROM seed_lot l
  RETURNING 1)
INSERT INTO seed_log (section, action, n) SELECT 'Nhập kho vật liệu', 'thêm lô', count(*) FROM ins;
INSERT INTO seed_log (section, action, n) SELECT 'Nhập kho vật liệu', 'vật liệu được nhập', count(*) FROM seed_material;
INSERT INTO seed_log (section, action, n)
SELECT 'Nhập kho vật liệu', 'vật liệu trong bảng chưa có trên DB', count(*) FROM d_stock d, seed_opt o
WHERE o.stock AND NOT EXISTS (SELECT 1 FROM "MATERIAL_CATALOG_ITEM" m WHERE NOT m."IsDeleted" AND upper(m."Name") = upper(d.name));

-- ===== 3. Tài khoản khách cho bệnh nhân đã có hồ sơ =====
-- Chọn bệnh nhân chưa lưu trữ, chưa có liên kết VERIFIED, số điện thoại di động 10 số không trùng bệnh nhân khác
-- và chưa là tên đăng nhập / số điện thoại của tài khoản nào. Tên đăng nhập = số điện thoại (như khi khách tự đăng ký).
CREATE TEMP TABLE seed_patient ON COMMIT DROP AS
SELECT p."Id" AS patient_id, p."PatientCode", p."FullName", p."Phone", p."BirthDate"
FROM "PATIENT_PROFILE" p, seed_opt o
WHERE o.accounts > 0 AND NOT p."IsArchived" AND p."Phone" ~ '^0[0-9]{9}$'
  AND NOT EXISTS (SELECT 1 FROM "PATIENT_PROFILE" q WHERE q."Phone" = p."Phone" AND q."Id" <> p."Id")
  AND NOT EXISTS (SELECT 1 FROM "PATIENT_ACCOUNT_LINK" k WHERE k."PatientId" = p."Id" AND k."Status" IN ('VERIFIED', 'PENDING'))
  AND NOT EXISTS (SELECT 1 FROM "USER_ACCOUNT" u WHERE upper(u."UserName") = p."Phone" OR u."PhoneNumber" = p."Phone")
ORDER BY p."CreatedAt", p."Id"
LIMIT greatest(0, (SELECT accounts FROM seed_opt)
  - (SELECT count(*) FROM "PATIENT_ACCOUNT_LINK" k WHERE k."Details" ->> 'VerificationNote' = 'Tạo sẵn cho demo (seed-demo-stock-accounts)'));
CREATE TEMP TABLE seed_account (patient_id int, account_id int) ON COMMIT DROP;
WITH ins AS (
  INSERT INTO "USER_ACCOUNT" ("UserName", "PhoneNumber", "Email", "EmailConfirmed", "PasswordHash", "FullName", "AccountType",
    "IsActive", "AssignedRoles", "CreatedAt", "UpdatedAt", "Version")
  SELECT s."Phone", s."Phone", NULL, FALSE, o.password_hash, s."FullName", 'Public', TRUE, ARRAY['Patient'], now(), now(), 1
  FROM seed_patient s, seed_opt o
  RETURNING "Id", "PhoneNumber")
INSERT INTO seed_account SELECT s.patient_id, ins."Id" FROM ins JOIN seed_patient s ON s."Phone" = ins."PhoneNumber";
WITH ins AS (
  INSERT INTO "PATIENT_ACCOUNT_LINK" ("AccountId", "PatientId", "RequestCode", "Status", "DeclaredFullName", "RequestedAt", "Version", "Details")
  SELECT a.account_id, a.patient_id,
         'LK-' || to_char(o.today, 'YYMMDD') || '-' || upper(substr(md5(random()::text || a.account_id::text), 1, 6)),
         'VERIFIED', s."FullName", now(), 1,
         jsonb_build_object('DeclaredPatientCode', s."PatientCode", 'DeclaredBirthDate', s."BirthDate",
           'ReviewedAt', now(), 'VerificationNote', 'Tạo sẵn cho demo (seed-demo-stock-accounts)',
           'RequestNote', NULL, 'DecisionReason', NULL, 'PublicNote', NULL, 'RevokedAt', NULL, 'WithdrawnAt', NULL)
  FROM seed_account a JOIN seed_patient s ON s.patient_id = a.patient_id, seed_opt o
  RETURNING 1)
INSERT INTO seed_log (section, action, n) SELECT 'Tài khoản khách', 'thêm tài khoản + liên kết hồ sơ', count(*) FROM ins;

-- ===== 4. Đặt lại mật khẩu mọi tài khoản hiện có (chỉ khi reset_passwords = 1) =====
-- Tài khoản vừa tạo ở bước 3 đã có cùng hash. Mở khóa đăng nhập: AccessFailedCount = 0, LockoutEnd = null.
WITH upd AS (
  UPDATE "USER_ACCOUNT" u
  SET "PasswordHash" = o.password_hash,
      "AuthData" = jsonb_set(jsonb_set(COALESCE(u."AuthData", '{}'::jsonb), '{AccessFailedCount}', '0'::jsonb, true), '{LockoutEnd}', 'null'::jsonb, true)
  FROM seed_opt o
  WHERE o.reset_passwords AND u."PasswordHash" IS DISTINCT FROM o.password_hash
  RETURNING u."AccountType")
INSERT INTO seed_log (section, action, n)
SELECT 'Đặt lại mật khẩu', 'tài khoản ' || t, (SELECT count(*) FROM upd WHERE "AccountType" = t)
FROM (VALUES ('Staff'), ('Public')) v(t), seed_opt o WHERE o.reset_passwords;

SELECT section AS "Mục", action AS "Thao tác", n AS "Số lượng" FROM seed_log ORDER BY pos;
\if :show_accounts
SELECT s."PatientCode" AS "Mã BN", s."FullName" AS "Họ tên", s."Phone" AS "Tên đăng nhập"
FROM seed_patient s JOIN seed_account a ON a.patient_id = s.patient_id ORDER BY s."PatientCode";
\endif

\if :apply
COMMIT;
\echo 'Đã COMMIT.'
\else
ROLLBACK;
\echo 'Chạy thử: đã ROLLBACK, không ghi gì. Thêm apply=1 (-Apply) để ghi thật.'
\endif

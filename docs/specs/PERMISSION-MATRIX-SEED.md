# Seed phân quyền động theo ma trận SRS (Development)

Seeder: `backend/src/DCMS.Infrastructure/Features/Settings/DevelopmentAccessGroupSeeder.cs`.
Chạy tự động trong `-SeedDemo` (chỉ môi trường Development), sau bước seed chi nhánh / thành viên. Ai pull code về chỉ cần
chạy lại lệnh seed demo (chạy lại an toàn, không đổi tài khoản có sẵn):

```powershell
& .\infrastructure\scripts\start-api.ps1 -Migrate -SeedDemo
```

Chỉ seed lại nhóm quyền: `& .\infrastructure\scripts\start-api.ps1 -SeedAccessGroups`.

Seeder làm gì:
- Tạo/cập nhật 3 nhóm quyền `MATRIX-ADMIN`, `MATRIX-DENTIST`, `MATRIX-ASSISTANT` theo ma trận vai trò / hành động
  (bản nháp SRS I.4.4). Chạy lại thì grant của 3 nhóm này được đặt lại đúng theo ma trận.
- Gán nhóm cho tài khoản demo **một vai trò** chưa có nhóm: `admin.demo`, `dentist.demo`, `dentist.b.demo`,
  `assistant.demo`, `assistant.b.demo`, với các chi nhánh họ đang là thành viên. Không ghi đè nhóm đã gán tay; bỏ qua
  tài khoản nhiều vai trò (ví dụ `dual.demo`, hoặc `dentist.demo` nếu DB dev đã thêm vai trò khác).
- Không đụng tới Clinic Owner (chủ phòng khám không bị nhóm quyền giới hạn) và tài khoản Patient/Guest (quyền khách hàng
  không đi qua nhóm quyền).

Khi đã gán nhóm, grant của nhóm **thay hẳn** quyền mặc định của vai trò (`SettingsAccess.ResolveAsync`). Muốn quay về
quyền mặc định: bỏ gán nhóm trong Thiết lập → Nhóm quyền.

## Ma trận → grant

| Ma trận | Admin | Dentist | Clinic Assistant |
|---|---|---|---|
| Staff account, role assignment | `accounts.*`, `access-groups.read/manage`, `staff.access.assign`, `settings.read` | – | – |
| Clinic report | `finance.read`, `finance.statistics.read`, `finance.work-statistics.read` | – | – |
| Working schedule | – | `working-schedules.read/manage` | – |
| Appointment view | – | `appointments.read` | `appointments.read` |
| Appointment book / change / cancel | – | – | `appointments.create/reschedule/cancel/no-show` |
| Patient support | – | – | `appointments.support.handle`, `care-tasks.escalate` |
| Check in | – | (`reception.read`)* | `reception.read`, `reception.check-in` |
| Patient search / profile | – | (`patients.read`)* | `patients.read/manage/create/update/archive` |
| Link verify | – | – | `patient-links.read/verify` |
| Examination | – | `examinations.read/manage` | (`examinations.read`)* |
| Clinical document add / review / organize | – | `documents.read/upload/review/delete` | `documents.read/upload` |
| X-ray AI analysis | – | qua `documents.review` | – |
| Investigation results | – | `investigations.results.receive` | – |
| Treatment plan, activity, follow-up, medication used | – | `treatment.*` (dossiers, items, plan, revisions, visits, actuals, progress, templates, lab) | – |
| Lab work tracking (gửi xưởng / nhận về, swimlane D, E) | – | `treatment.lab.read/track/manage` | `treatment.lab.read/track` (không lập/sửa/xóa phiếu labo) |
| Prescription | – | `prescriptions.read/manage` | `prescriptions.read` (xác nhận đơn khi phát thuốc) |
| Medical bill, cash payment | – | – | `treatment.read`, `finance.read`, `finance.payments.create` |
| Follow-up list / contact | – | – | `care-tasks.read/manage` |
| Medicine catalog view | – | – | `settings.read`, `catalog.medicines.read` |
| Service catalog | – | `settings.read`, `treatment.prices.read/manage`, `catalog.services.export` | – |

\* Grant chỉ đọc thêm vào vì màn hình cần (ma trận ghi "No"): bác sĩ cần xem bệnh nhân và hàng chờ để khám; trợ lý cần
`examinations.read` vì đây là grant cha của `documents.read`.

## Chưa seed được (khác ma trận)

| Dòng ma trận | Lý do |
|---|---|
| Clinic Owner: No cho đặt / đổi / hủy lịch, Full cho lịch làm việc… | Owner luôn có mọi quyền vai trò cho phép, không gán nhóm được. |
| Admin, Patient account Lock / Unlock / Restore | Hệ thống chỉ khóa tài khoản Staff. |
| Notification (Admin/Dentist/Assistant: No) | Nhóm không có `notifications.*`, nhưng thông báo cá nhân vẫn tới qua SignalR/push. |
| Patient: Pay medical bill; Own medical record; Guest booking | Quyền khách hàng theo vai trò Patient/Guest và liên kết hồ sơ, không qua nhóm quyền. |
| Payment correction, medication dispensing, medicine receipt, medicine stock count | Chưa có chức năng (chỉ vật tư mới có tồn kho). |
| Treatment medication (Assistant Restricted⁴) | Chưa có grant riêng; ghi thuốc đã dùng nằm trong `treatment.actuals.*` của bác sĩ. |
| Chatbot support, reminder preferences | Chưa có chức năng. |

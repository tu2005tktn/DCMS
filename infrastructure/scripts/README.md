# Scripts

- `initialize-development.ps1`: generate missing JWT/demo secrets in ignored root `.env`, preserve existing values.
- `import-development-env.ps1`: dot-source to load database/auth settings and the local/global .NET command without printing secrets.
- `start-api.ps1`: run the API; `-Migrate` applies pending migrations, `-SeedDemo` adds missing synthetic accounts in Development (including the access groups of `docs/specs/PERMISSION-MATRIX-SEED.md`) and then exits; `-SeedAccessGroups` runs only the access-group seed.
- `test-accounts.ps1`: PostgreSQL integration tests in isolated schemas; `-Browser` runs real API/Vite browser tests with the local demo password.

See [account setup and testing](../../docs/implementation/RUN-ACCOUNTS.vi.md).

- `sync-clinic-catalog.ps1`: đồng bộ danh mục khám/điều trị (dịch vụ, kế hoạch mẫu, vật tư, chẩn đoán ICD-10, thuốc, labo, tham chiếu) từ `infrastructure/seed/clinic-catalog-sync.sql`, chỉ thêm mục thiếu, mặc định chạy thử; `-SshHost` để chạy trên server. Xem `docs/specs/CLINIC-CATALOG-SYNC.vi.md`.
- `import-clinic-catalog.ps1` (lỗi thời, tệp SQL không khớp lược đồ hiện tại): nạp `infrastructure/seed/clinic-catalog.seed.sql` (dịch vụ, kế hoạch điều trị, vật liệu, labo) vào PostgreSQL Docker; xem `docs/specs/CLINIC-CATALOG-SQL-SEED.md`.

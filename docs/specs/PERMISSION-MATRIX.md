# DCMS Permission Matrix (SRS I.4.4) — code-derived, 2026-11-29

> Thay cho bảng ở `SRS-FIX-GUIDE.md` §3.3. Lấy từ code: `SettingsGrants.RoleAllows` / `SettingsGrants.Legacy`,
> `ScreenGrants.Allows`, `SettingsAccess.ResolveAsync` và các kiểm tra trong service. Khi code đổi, sửa bảng này.

> Seed nhóm quyền theo ma trận bản nháp SRS (Development): xem [`PERMISSION-MATRIX-SEED.md`](PERMISSION-MATRIX-SEED.md).

## How permissions are resolved (dynamic permissions)

1. **Fixed role** (`AccountRoles`): Admin, Dentist, Clinic Assistant, Clinic Owner (staff); Patient, Guest (customer).
   Clinic Owner always also holds Dentist; Patient also holds Guest.
2. **Default screen/action grants**: a staff member with no access group gets the default grants of their role
   (`SettingsGrants.Legacy`). The columns below show these defaults.
3. **Access group (dynamic, per branch)**: the Clinic Owner (or an Admin holding `access-groups.manage`) creates groups
   with a base role (Admin, Dentist or Clinic Assistant), ticks screen/action grants and assigns a group to a staff member
   for selected branches. Once a group is assigned, **its grants replace the role defaults** — they can narrow or extend
   them — and the staff member only acts in the assigned branches. A non-owner can only hand out grants they hold.
4. **Clinic Owner** is never limited by a group: the owner holds every grant the Owner role allows, in every active branch.
5. **Per-service checks still apply** whatever the grant: branch membership, the treating/assigned dentist, record status,
   `CanManageSchedules` on the branch membership, verified patient link.

Legend: **Full** — allowed by default within the user's branches; **Restricted n** — allowed with the condition in note n;
**No** — not allowed by default; **No⁶ / Restricted⁶** — default as shown, but can be granted through an access group (note 6).

| Entity | Action | Admin | Dentist | Clinic Assistant | Patient | Guest | Clinic Owner |
|---|---|---|---|---|---|---|---|
| User session | Sign in / Sign out | Full | Full | Full | Restricted¹ | Restricted¹ | Full |
| User account | Recover own account access | Restricted¹ | Restricted¹ | Restricted¹ | Restricted¹ | No | Restricted¹ |
| Staff account | Create / Edit / Lock / Unlock / Reset access | Full | No | No | No | No | No |
| Role assignment | Assign / Revoke supported roles | Full | No | No | No | No | No |
| Access group | Create / Edit groups; assign a group and branches to staff | No⁶ | No | No | No | No | Full |
| Patient account | Register | No | No | No | Restricted¹ | Restricted¹ | No |
| Patient account | Lock / Unlock / Restore access | No | No | No | No | No | No |
| Patient–account link | Request own record linkage | No | No | No | Restricted¹ | No | No |
| Patient–account link | Verify / Reject / Revoke linkage | No | No | Full | No | No | No |
| Family record access | Request access to a relative's record / Review request | No | No | Full (review) | Restricted³ (request) | No | No |
| Working schedule | View | Restricted² | Restricted² | Restricted² | No | No | Full |
| Working schedule | Create / Edit / Publish working hours and breaks | Restricted² | Restricted² | Restricted² | No | No | Full |
| Booking settings | View / Edit slot step and booking rules | Restricted² | Restricted² | Restricted² | No | No | Full |
| Appointment | Book appointment | No | Restricted⁷ | Full | Restricted³ | Restricted³ | Restricted⁷ |
| Appointment | View appointment details and status | No | Restricted² | Full | Restricted³ | Restricted³ | Full |
| Appointment | Change / Cancel / Record no-show | No | No⁶ | Full | Restricted³ (change/cancel) | Restricted³ (change/cancel) | No |
| Appointment support | Handle change/cancel requests (support inbox) | No⁶ | No⁶ | Full | No | No | No |
| Patient reception | Check in patient | No | No | Full | No | No | Full |
| Patient record | Search / View patient records | No | Full | Full | No | No | Full |
| Patient profile | Create / Edit / Archive administrative information | No | No | Full | No | No | No |
| Examination | Record / Complete examination | No | Restricted² | No (view only) | No | No | Restricted² |
| Clinical document | Add / Upload document | No | Restricted² | Restricted⁴ | No | No | Restricted² |
| Clinical document | Review / Confirm clinical documents | No | Restricted² | No | No | No | Restricted² |
| Clinical document | Delete image / document | No | Restricted² | Restricted⁴ | No | No | Restricted² |
| X-ray analysis | Request AI caries analysis / Review suggested findings | No | Restricted² | No | No | No | Restricted² |
| Investigation | Order investigations / Receive results | No | Restricted² | Restricted⁴ (receive results) | No | No | Restricted² |
| Treatment record | Create / Edit / Close treatment dossier and plan | No | Restricted² | No | No | No | Restricted² |
| Treatment activity | Record treatment work, actual progress and results | No | Restricted² | No | No | No | Restricted² |
| Follow-up instruction | Set next visit / re-check / warranty step in the treatment sheet | No | Restricted² | No | No | No | Restricted² |
| Treatment template | View / Create / Publish treatment templates | No | Full | No | No | No | Full |
| Prescription | Prescribe medication and care instructions | No | Restricted² | No (read / print only) | Restricted⁵ (view own) | No | Restricted² |
| Lab order | Create / Edit lab orders | No | Restricted² | No | No | No | Restricted² |
| Lab order | Track lab order status | No | Full | No⁶ | No | No | Full |
| Treatment payment | Record cash payment, deposit, PayOS QR order, deposit allocation / forfeit | No | No⁶ | No⁶ | No | No | Full |
| Treatment payment | View payment context and balance of a dossier | No | No⁶ | No⁶ | No | No | Full |
| Commercial approval | Approve discounts / deposit exceptions | Full | Full | No | No | No | Full |
| Service catalog | Create / Edit services and reference prices | Full | Full | No | No | No | Full |
| Medicine catalog | View / Add medicine definitions | No⁶ | Full | No | No | No | Full |
| Medicine catalog | Edit / Deactivate / Export medicines | No⁶ | No | No | No | No | Full |
| Materials & suppliers | Catalogs of materials, suppliers, lab work types | No⁶ | Full | No | No | No | Full |
| Materials stock | Purchases, stock by batch, usage history | No⁶ | Full | No | No | No | Full |
| Customer care | View follow-up list / Contact patient / Record outcome / Escalate | No | Full | Full | No | No | Full |
| Clinic report | Work / service statistics | No⁶ | Restricted² | Full | No | No | Full |
| Clinic report | Financial statistics | No⁶ | No⁶ | No⁶ | No | No | Full |
| System settings | General settings, branches, chairs, reference catalogs, settings audit | No⁶ | No | No | No | No | Full |
| Notification | View notifications / Mark read / Register push device | Full | Full | Full | Restricted³ | No | Full |
| Own medical record | View completed examinations, treatment, prescriptions and permitted documents | No | No | No | Restricted⁵ | No | No |

### Notes

¹ **Own account / identity verification** — limited to the user's own account and the sign-in, registration or recovery checks
(Google sign-in or password; recovery code by e-mail). Guests have no account, so they cannot recover one.

² **Authorized professional scope** — the user must be an active member of the branch, and the action is limited to the
relevant record: a dentist sees and edits only their own schedule and the appointments, visits and dossiers they treat;
a member flagged `CanManageSchedules` on the branch manages and sees every schedule and appointment of that branch.
Work statistics of a dentist show only their own work. The Clinic Owner has this scope in every branch.

³ **Controlled booking / support scope** — limited to the person's own bookings, family members, notifications and support
requests. A guest books and requests support through the public endpoints with phone verification; the web and mobile apps
currently ask the person to sign in before booking.

⁴ **Delegated assistant task** — the Clinic Assistant may upload, delete own uploads and receive investigation results
under the clinic workflow, but cannot review documents, run AI analysis or make dentist-only clinical decisions.

⁵ **Verified patient access** — requires a verified patient–account link (or an approved family access) and covers
completed records only.

⁶ **Dynamic grant** — not allowed by the role default, but the Clinic Owner can grant it through an access group
(for example `finance.payments.create` for a cashier group with base role Clinic Assistant, or `appointments.reschedule`
for a dentist group). Per-service checks (note ²) still apply. An Admin group can receive settings, branch/chair, access-group,
catalog, materials and statistics grants; Admin holds no clinical grant by default.

⁷ **Follow-up booking** — a dentist (and the Clinic Owner as dentist) can book only the next visit of a treatment dossier
they own; counter booking for any patient is a Clinic Assistant task (or a dynamic grant `appointments.create`).

### Removed from the earlier draft (not implemented)

Medical bill table and bill payment by the patient (payments are ledger rows recorded by staff; the patient pays by scanning
the PayOS QR shown at the counter), payment correction, medication dispensing, medicine receipt and medicine stock count
(only materials have stock), chatbot support, reminder-preference settings, and locking customer accounts.

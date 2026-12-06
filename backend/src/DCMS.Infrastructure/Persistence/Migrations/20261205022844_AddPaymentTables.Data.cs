namespace DCMS.Infrastructure.Persistence.Migrations
{
    // Moves the finance rows that lived in AUDIT_LOG (FinanceLedger, FinancePayOsOrder, FinancePayOsCancelled) and the
    // payments kept in the cold FinanceLegacyArchive into PAYMENT, PAYMENT_ALLOCATION, PAYOS_ORDER and PAYOS_ORDER_LINE.
    // Everything runs in the migration transaction: the preflight and the verification RAISE, which rolls it all back.
    // Run infrastructure/scripts/finance-tables-preflight.sql on a copy of production first.
    public partial class AddPaymentTables
    {
        internal const string MoveFinanceRowsSql = """
            DROP TABLE IF EXISTS fin_ledger, fin_order, fin_legacy, fin_legacy_seq, fin_old, fin_new;

            CREATE TEMP TABLE fin_ledger ON COMMIT DROP AS
            SELECT a."StorageId" AS id, a."Action" AS action, a."ActorId" AS actor_id, a."At" AS at,
                a."PatientId" AS row_patient_id, a."BranchId" AS row_branch_id,
                COALESCE(a."PatientId", d."PatientId") AS patient_id, COALESCE(a."BranchId", d."BranchId") AS branch_id,
                d."Id" AS dossier_id, a."Target" AS target, a."PayloadJson" AS p
            FROM "AUDIT_LOG" a LEFT JOIN "TREATMENT_DOSSIER" d ON d."Id"::text = a."Target"
            WHERE a."AuditType" = 'FinanceLedger';

            CREATE TEMP TABLE fin_order ON COMMIT DROP AS
            SELECT a."StorageId" AS id, a."Action" AS purpose, a."At" AS at, a."ActorId" AS row_actor_id,
                COALESCE(a."PatientId", d."PatientId") AS patient_id, COALESCE(a."BranchId", d."BranchId") AS branch_id,
                d."Id" AS dossier_id, a."Target" AS target, a."PayloadJson" AS p
            FROM "AUDIT_LOG" a LEFT JOIN "TREATMENT_DOSSIER" d ON d."Id"::text = a."Target"
            WHERE a."AuditType" = 'FinancePayOsOrder';

            CREATE TEMP TABLE fin_legacy ON COMMIT DROP AS
            SELECT a."Target" AS source, a."At" AS archived_at, item.row
            FROM "AUDIT_LOG" a CROSS JOIN LATERAL jsonb_array_elements(a."PayloadJson"->'rows') item(row)
            WHERE a."AuditType" = 'FinanceLegacyArchive';

            -- 1. Preflight: stop before copying anything the new foreign keys or checks would reject.
            DO $preflight$
            DECLARE bad text;
            BEGIN
                SELECT string_agg(id::text || ' (' || coalesce(target, 'null') || ')', ', ') INTO bad FROM (
                    SELECT id, target FROM fin_ledger WHERE dossier_id IS NULL
                    UNION ALL SELECT id, target FROM fin_order WHERE dossier_id IS NULL LIMIT 20) x;
                IF bad IS NOT NULL THEN
                    RAISE EXCEPTION 'Finance rows whose Target is not an existing treatment dossier: %', bad;
                END IF;

                SELECT string_agg(code, ', ') INTO bad FROM (
                    SELECT p->>'orderCode' AS code FROM fin_order GROUP BY 1 HAVING count(*) > 1 LIMIT 20) x;
                IF bad IS NOT NULL THEN RAISE EXCEPTION 'Duplicate PayOS order codes: %', bad; END IF;

                SELECT string_agg(id::text, ', ') INTO bad FROM (
                    SELECT o.id FROM fin_order o
                    WHERE NOT EXISTS (SELECT 1 FROM "USER_ACCOUNT" u
                        WHERE u."Id" = COALESCE((o.p->>'actorId')::int, o.row_actor_id)) LIMIT 20) x;
                IF bad IS NOT NULL THEN RAISE EXCEPTION 'PayOS orders whose creator account is missing: %', bad; END IF;

                -- A deposit's lab share lowers the unused deposit, so a lab order it names must still exist.
                SELECT string_agg(DISTINCT l.id::text, ', ') INTO bad
                FROM fin_ledger l
                CROSS JOIN LATERAL jsonb_array_elements(COALESCE(l.p->'labPriority', '[]'::jsonb)
                    || COALESCE(l.p->'labLines', '[]'::jsonb)) x(row)
                WHERE NOT EXISTS (SELECT 1 FROM "LAB_ORDER" lab WHERE lab."Id"::text = x.row->>'labOrderId');
                IF bad IS NOT NULL THEN
                    RAISE EXCEPTION 'Finance ledger rows that name a deleted lab order: %', bad;
                END IF;

                SELECT string_agg(id::text, ', ') INTO bad FROM (
                    SELECT id FROM fin_ledger
                    WHERE action IN ('AdvanceCash', 'AdvanceTransfer', 'AdvanceForfeited')
                      AND COALESCE((p->>'amountVnd')::bigint, 0) <= 0
                    UNION ALL
                    SELECT l.id FROM fin_ledger l
                    WHERE l.action IN ('TreatmentCashPayment', 'TreatmentTransferPayment', 'AdvanceApplied')
                      AND (SELECT COALESCE(sum((x.row->>'amountVnd')::bigint), 0)
                           FROM jsonb_array_elements(COALESCE(l.p->'lines', '[]'::jsonb)
                               || COALESCE(l.p->'labLines', '[]'::jsonb)) x(row)) <= 0
                    LIMIT 20) x;
                IF bad IS NOT NULL THEN RAISE EXCEPTION 'Finance ledger rows without a positive amount: %', bad; END IF;
            END $preflight$;

            -- 2. PayOS orders and what each asked to pay. The first cancel wins (cancel was not idempotent).
            INSERT INTO "PAYOS_ORDER" ("Id", "DossierId", "PatientId", "BranchId", "Purpose", "ActorId", "OrderCode",
                "AmountVnd", "PaymentLinkId", "QrCode", "BankBin", "AccountNumber", "AccountName",
                "CreatedAt", "ExpiresAt", "CancelledAt", "CancelledBy")
            SELECT o.id, o.dossier_id, o.patient_id, o.branch_id, o.purpose,
                COALESCE((o.p->>'actorId')::int, o.row_actor_id), (o.p->>'orderCode')::bigint, (o.p->>'amountVnd')::bigint,
                COALESCE(o.p->>'paymentLinkId', ''), COALESCE(o.p->>'qrCode', ''), COALESCE(o.p->>'bankBin', ''),
                COALESCE(o.p->>'accountNumber', ''), COALESCE(o.p->>'accountName', ''),
                o.at, (o.p->>'expiresAt')::timestamptz, c.at,
                CASE WHEN c.at IS NULL THEN NULL
                     WHEN EXISTS (SELECT 1 FROM "USER_ACCOUNT" u WHERE u."Id" = c.actor_id) THEN c.actor_id
                     ELSE COALESCE((o.p->>'actorId')::int, o.row_actor_id) END
            FROM fin_order o
            LEFT JOIN LATERAL (SELECT x."At" AS at, x."ActorId" AS actor_id FROM "AUDIT_LOG" x
                WHERE x."AuditType" = 'FinancePayOsCancelled' AND x."PayloadJson"->>'orderId' = o.id::text
                ORDER BY x."At", x."StorageId" LIMIT 1) c ON TRUE;

            INSERT INTO "PAYOS_ORDER_LINE" ("Id", "OrderId", "ActivityId", "LabOrderId", "AmountVnd")
            SELECT gen_random_uuid(), o.id, (x.row->>'activityId')::uuid, NULL, sum((x.row->>'amountVnd')::bigint)
            FROM fin_order o CROSS JOIN LATERAL jsonb_array_elements(COALESCE(o.p->'lines', '[]'::jsonb)) x(row)
            WHERE EXISTS (SELECT 1 FROM "CLINICAL_ACTIVITY" a WHERE a."Id"::text = x.row->>'activityId')
            GROUP BY o.id, (x.row->>'activityId')::uuid HAVING sum((x.row->>'amountVnd')::bigint) > 0
            UNION ALL
            SELECT gen_random_uuid(), o.id, NULL, (x.row->>'labOrderId')::uuid, sum((x.row->>'amountVnd')::bigint)
            FROM fin_order o CROSS JOIN LATERAL jsonb_array_elements(COALESCE(o.p->'labLines', '[]'::jsonb)) x(row)
            GROUP BY o.id, (x.row->>'labOrderId')::uuid HAVING sum((x.row->>'amountVnd')::bigint) > 0;

            -- 3. One PAYMENT per ledger row. A PayOS order settled twice keeps its link on the first payment only.
            INSERT INTO "PAYMENT" ("Id", "RequestKey", "DossierId", "PatientId", "BranchId", "Kind", "Method",
                "AmountVnd", "PaidOn", "RecordedAt", "ActorId", "PayOsOrderId", "Note", "ExpectedVersion", "Source")
            SELECT l.id,
                CASE WHEN l.action IN ('TreatmentTransferPayment', 'AdvanceTransfer') THEN NULL ELSE l.id END,
                l.dossier_id, l.patient_id, l.branch_id,
                CASE WHEN l.action IN ('TreatmentCashPayment', 'TreatmentTransferPayment') THEN 'TreatmentPayment'
                     WHEN l.action IN ('AdvanceCash', 'AdvanceTransfer') THEN 'AdvanceReceived'
                     ELSE l.action END,
                CASE WHEN l.action IN ('TreatmentCashPayment', 'AdvanceCash') THEN 'Cash'
                     WHEN l.action IN ('TreatmentTransferPayment', 'AdvanceTransfer') THEN 'Transfer' END,
                CASE WHEN l.action IN ('AdvanceCash', 'AdvanceTransfer', 'AdvanceForfeited') THEN (l.p->>'amountVnd')::bigint
                     ELSE (SELECT COALESCE(sum((x.row->>'amountVnd')::bigint), 0)
                           FROM jsonb_array_elements(COALESCE(l.p->'lines', '[]'::jsonb)
                               || COALESCE(l.p->'labLines', '[]'::jsonb)) x(row)) END,
                COALESCE((l.p->>'paidOn')::date, (l.at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date),
                l.at,
                (SELECT u."Id" FROM "USER_ACCOUNT" u WHERE u."Id" = l.actor_id),
                CASE WHEN s.first_settlement THEN s.order_id END,
                CASE WHEN l.action = 'AdvanceForfeited' THEN COALESCE(l.p->>'reason', '')
                     WHEN s.order_id IS NOT NULL AND NOT s.first_settlement
                         THEN 'Thanh toán PayOS trùng của lệnh ' || s.order_id::text END,
                CASE WHEN l.action = 'AdvanceForfeited' THEN (l.p->>'expectedVersion')::int END,
                'App'
            FROM fin_ledger l
            LEFT JOIN LATERAL (
                SELECT o."Id" AS order_id,
                    l.id = (SELECT f.id FROM fin_ledger f
                        WHERE f.action IN ('TreatmentTransferPayment', 'AdvanceTransfer') AND f.p->>'orderId' = l.p->>'orderId'
                        ORDER BY f.at, f.id LIMIT 1) AS first_settlement
                FROM "PAYOS_ORDER" o
                WHERE l.action IN ('TreatmentTransferPayment', 'AdvanceTransfer') AND o."Id"::text = l.p->>'orderId') s ON TRUE
            WHERE l.action <> 'DossierCancelled';

            -- 4. Allocations. A lab share taken first under the 30% rule (labPriority) is carved out of its activity.
            INSERT INTO "PAYMENT_ALLOCATION" ("Id", "PaymentId", "ActivityId", "LabOrderId", "AmountVnd")
            WITH lines AS (
                SELECT l.id AS payment_id, (x.row->>'activityId')::uuid AS activity_id,
                    (x.row->>'amountVnd')::bigint - COALESCE((
                        SELECT sum((pr.row->>'amountVnd')::bigint)
                        FROM jsonb_array_elements(COALESCE(l.p->'labPriority', '[]'::jsonb)) pr(row)
                        JOIN "LAB_ORDER" lab ON lab."Id"::text = pr.row->>'labOrderId'
                        WHERE lab."ActivityId"::text = x.row->>'activityId'), 0) AS amount
                FROM fin_ledger l CROSS JOIN LATERAL jsonb_array_elements(COALESCE(l.p->'lines', '[]'::jsonb)) x(row)
                WHERE l.action IN ('TreatmentCashPayment', 'TreatmentTransferPayment', 'AdvanceApplied'))
            SELECT gen_random_uuid(), payment_id, activity_id, NULL, sum(amount)
            FROM lines
            WHERE EXISTS (SELECT 1 FROM "CLINICAL_ACTIVITY" a WHERE a."Id" = lines.activity_id)
            GROUP BY payment_id, activity_id HAVING sum(amount) > 0;

            INSERT INTO "PAYMENT_ALLOCATION" ("Id", "PaymentId", "ActivityId", "LabOrderId", "AmountVnd")
            SELECT gen_random_uuid(), l.id, NULL, (x.row->>'labOrderId')::uuid, sum((x.row->>'amountVnd')::bigint)
            FROM fin_ledger l
            CROSS JOIN LATERAL jsonb_array_elements(COALESCE(l.p->'labPriority', '[]'::jsonb)
                || COALESCE(l.p->'labLines', '[]'::jsonb)) x(row)
            WHERE l.action <> 'DossierCancelled'
            GROUP BY l.id, (x.row->>'labOrderId')::uuid HAVING sum((x.row->>'amountVnd')::bigint) > 0;

            -- 5. Receipt numbers per branch, after the numbers the old BRANCH_RECEIPT_SEQUENCE had issued.
            CREATE TEMP TABLE fin_legacy_seq ON COMMIT DROP AS
            SELECT (row->>'BranchId')::int AS branch_id, max((row->>'NextNumber')::bigint - 1) AS last_no
            FROM fin_legacy WHERE source = 'BRANCH_RECEIPT_SEQUENCE' GROUP BY 1;

            UPDATE "PAYMENT" p SET "ReceiptNo" = n.no
            FROM (SELECT x."Id", COALESCE(s.last_no, 0)
                    + row_number() OVER (PARTITION BY x."BranchId" ORDER BY x."RecordedAt", x."Id") AS no
                  FROM "PAYMENT" x LEFT JOIN fin_legacy_seq s ON s.branch_id = x."BranchId"
                  WHERE x."Source" = 'App' AND x."Kind" IN ('TreatmentPayment', 'AdvanceReceived')) n
            WHERE n."Id" = p."Id";

            UPDATE "SCHEDULING_BRANCH" b SET "LastPaymentReceiptNo" = GREATEST(
                COALESCE((SELECT s.last_no FROM fin_legacy_seq s WHERE s.branch_id = b."Id"), 0),
                COALESCE((SELECT max(p."ReceiptNo") FROM "PAYMENT" p WHERE p."BranchId" = b."Id"), 0));

            -- 6. Cancelling a dossier is an event, not money: its replay record becomes a treatment command receipt.
            INSERT INTO "COMMAND_RECEIPT" ("StorageId", "ReceiptType", "RequestKey", "Fingerprint", "ResultJson",
                "ActorId", "Command", "DossierId")
            SELECT gen_random_uuid(), 'TreatmentReceipt', l.id,
                encode(sha256(convert_to((l.p->>'expectedVersion') || E'\n' || COALESCE(l.p->>'reason', ''), 'UTF8')), 'hex'),
                jsonb_build_object('status', 'Cancelled', 'reason', l.p->>'reason',
                    'expectedVersion', (l.p->>'expectedVersion')::int, 'at', l.at),
                COALESCE(l.actor_id, 0), 'PaymentCancelDossier', l.dossier_id
            FROM fin_ledger l WHERE l.action = 'DossierCancelled';

            -- 7. Payments of the finance tables removed on 13/11/2026, marked Source = 'Legacy'.
            INSERT INTO "PAYMENT" ("Id", "DossierId", "PatientId", "BranchId", "Kind", "Method", "AmountVnd",
                "PaidOn", "RecordedAt", "ActorId", "Source", "LegacyTable")
            SELECT (t.row->>'Id')::uuid, d."Id", (t.row->>'PatientId')::int, (t.row->>'BranchId')::int, 'TreatmentPayment',
                CASE WHEN t.row->>'Method' IN ('Transfer', 'BankTransfer') THEN 'Transfer' ELSE 'Cash' END,
                (t.row->>'TotalVnd')::bigint, (t.row->>'PaidOn')::date, (t.row->>'PaidOn')::date::timestamptz,
                (SELECT u."Id" FROM "USER_ACCOUNT" u WHERE u."Id"::text = t.row->>'CreatedBy'),
                'Legacy', 'TREATMENT_DOSSIER_PAYMENT'
            FROM fin_legacy t JOIN "TREATMENT_DOSSIER" d ON d."Id"::text = t.row->>'DossierId'
            WHERE t.source = 'TREATMENT_DOSSIER_PAYMENT' AND (t.row->>'TotalVnd')::bigint > 0;

            INSERT INTO "PAYMENT" ("Id", "DossierId", "PatientId", "BranchId", "Kind", "Method", "AmountVnd",
                "PaidOn", "RecordedAt", "ActorId", "Source", "LegacyTable")
            SELECT (r.row->>'Id')::uuid, d."Id", (r.row->>'PatientId')::int, (r.row->>'BranchId')::int,
                CASE WHEN r.row->>'Purpose' = 'Advance' THEN 'AdvanceReceived' ELSE 'TreatmentPayment' END,
                CASE WHEN r.row->>'Method' IN ('Transfer', 'BankTransfer') THEN 'Transfer' ELSE 'Cash' END,
                (r.row->>'AmountVnd')::bigint,
                (COALESCE((r.row->>'ConfirmedAt')::timestamptz, (r.row->>'CreatedAt')::timestamptz) AT TIME ZONE 'UTC')::date,
                COALESCE((r.row->>'ConfirmedAt')::timestamptz, (r.row->>'CreatedAt')::timestamptz),
                (SELECT u."Id" FROM "USER_ACCOUNT" u WHERE u."Id"::text = r.row->>'CreatedBy'),
                'Legacy', 'PAYMENT_RECEIPT'
            FROM fin_legacy r
            -- Old deposits were linked to a dossier through FINANCE_ADVANCE, never on the receipt itself.
            LEFT JOIN LATERAL (SELECT a.row->>'DossierId' AS dossier_id FROM fin_legacy a
                WHERE a.source = 'FINANCE_ADVANCE' AND a.row->>'PaymentId' = r.row->>'Id'
                  AND a.row->>'DossierId' IS NOT NULL LIMIT 1) adv ON TRUE
            JOIN "TREATMENT_DOSSIER" d ON d."Id"::text = COALESCE(r.row->>'DossierId', adv.dossier_id)
            WHERE r.source = 'PAYMENT_RECEIPT' AND r.row->>'State' = 'Posted' AND (r.row->>'AmountVnd')::bigint > 0;

            INSERT INTO "PAYMENT" ("Id", "DossierId", "PatientId", "BranchId", "Kind", "AmountVnd",
                "PaidOn", "RecordedAt", "ActorId", "Source", "LegacyTable")
            SELECT (a.row->>'Id')::uuid, d."Id", d."PatientId", d."BranchId", 'AdvanceApplied', (a.row->>'AmountVnd')::bigint,
                (COALESCE((a.row->>'AllocatedAt')::timestamptz, a.archived_at) AT TIME ZONE 'UTC')::date,
                COALESCE((a.row->>'AllocatedAt')::timestamptz, a.archived_at),
                (SELECT u."Id" FROM "USER_ACCOUNT" u WHERE u."Id"::text = a.row->>'AllocatedBy'),
                'Legacy', 'FINANCE_ADVANCE_ALLOCATION'
            FROM fin_legacy a
            JOIN fin_legacy i ON i.source = 'FINANCE_INVOICE_LINE' AND i.row->>'Id' = a.row->>'InvoiceLineId'
            JOIN fin_legacy c ON c.source = 'FINANCE_CHARGE' AND c.row->>'Id' = i.row->>'ChargeId'
            JOIN "TREATMENT_DOSSIER" d ON d."Id"::text = c.row->>'DossierId'
            WHERE a.source = 'FINANCE_ADVANCE_ALLOCATION' AND (a.row->>'AmountVnd')::bigint > 0;

            INSERT INTO "PAYMENT_ALLOCATION" ("Id", "PaymentId", "ActivityId", "LabOrderId", "AmountVnd")
            WITH legacy AS (
                SELECT p."Id" AS payment_id, (l.row->>'ActivityId')::uuid AS activity_id, (l.row->>'AmountVnd')::bigint AS amount
                FROM fin_legacy l JOIN "PAYMENT" p ON p."Id"::text = l.row->>'PaymentId'
                    AND p."LegacyTable" = 'TREATMENT_DOSSIER_PAYMENT'
                WHERE l.source = 'TREATMENT_DOSSIER_PAYMENT_LINE'
                UNION ALL
                SELECT p."Id", (c.row->>'ActivityId')::uuid, (a.row->>'AmountVnd')::bigint
                FROM fin_legacy a JOIN "PAYMENT" p ON p."Id"::text = a.row->>'PaymentId'
                    AND p."LegacyTable" = 'PAYMENT_RECEIPT' AND p."Kind" = 'TreatmentPayment'
                JOIN fin_legacy c ON c.source = 'FINANCE_CHARGE' AND c.row->>'Id' = a.row->>'ChargeId'
                    AND c.row->>'DossierId' = p."DossierId"::text
                WHERE a.source = 'PAYMENT_ALLOCATION'
                UNION ALL
                SELECT p."Id", (c.row->>'ActivityId')::uuid, (a.row->>'AmountVnd')::bigint
                FROM fin_legacy a JOIN "PAYMENT" p ON p."Id"::text = a.row->>'Id'
                    AND p."LegacyTable" = 'FINANCE_ADVANCE_ALLOCATION'
                JOIN fin_legacy i ON i.source = 'FINANCE_INVOICE_LINE' AND i.row->>'Id' = a.row->>'InvoiceLineId'
                JOIN fin_legacy c ON c.source = 'FINANCE_CHARGE' AND c.row->>'Id' = i.row->>'ChargeId'
                WHERE a.source = 'FINANCE_ADVANCE_ALLOCATION')
            SELECT gen_random_uuid(), payment_id, activity_id, NULL, sum(amount)
            FROM legacy
            WHERE EXISTS (SELECT 1 FROM "CLINICAL_ACTIVITY" x WHERE x."Id" = legacy.activity_id)
            GROUP BY payment_id, activity_id HAVING sum(amount) > 0;

            -- 8. Verification: the figures the old readers computed from the JSON must equal those from the new tables.
            CREATE TEMP TABLE fin_old ON COMMIT DROP AS
            SELECT 'paid-activity' AS metric, l.dossier_id, (x.row->>'activityId')::uuid AS key,
                sum((x.row->>'amountVnd')::bigint - COALESCE((
                    SELECT sum((pr.row->>'amountVnd')::bigint)
                    FROM jsonb_array_elements(COALESCE(l.p->'labPriority', '[]'::jsonb)) pr(row)
                    JOIN "LAB_ORDER" lab ON lab."Id"::text = pr.row->>'labOrderId'
                    WHERE lab."ActivityId"::text = x.row->>'activityId'), 0))::bigint AS amount
            FROM fin_ledger l
            JOIN "TREATMENT_DOSSIER" d ON d."Id" = l.dossier_id AND d."PatientId" = l.row_patient_id
                AND d."BranchId" = l.row_branch_id
            CROSS JOIN LATERAL jsonb_array_elements(l.p->'lines') x(row)
            WHERE l.action IN ('TreatmentCashPayment', 'TreatmentTransferPayment', 'AdvanceApplied')
              AND EXISTS (SELECT 1 FROM "CLINICAL_ACTIVITY" a WHERE a."Id"::text = x.row->>'activityId')
            GROUP BY l.dossier_id, (x.row->>'activityId')::uuid
            UNION ALL
            SELECT 'paid-lab', l.dossier_id, (x.row->>'labOrderId')::uuid, sum((x.row->>'amountVnd')::bigint)::bigint
            FROM fin_ledger l
            CROSS JOIN LATERAL jsonb_array_elements(COALESCE(l.p->'labPriority', '[]'::jsonb)
                || COALESCE(l.p->'labLines', '[]'::jsonb)) x(row)
            GROUP BY l.dossier_id, (x.row->>'labOrderId')::uuid
            UNION ALL
            SELECT 'advance-balance', l.dossier_id, NULL::uuid, sum(CASE
                WHEN l.action IN ('AdvanceCash', 'AdvanceTransfer') THEN (l.p->>'amountVnd')::bigint - COALESCE((
                    SELECT sum((x.row->>'amountVnd')::bigint) FROM jsonb_array_elements(COALESCE(l.p->'labPriority', '[]'::jsonb)
                        || COALESCE(l.p->'labLines', '[]'::jsonb)) x(row)), 0)
                ELSE -COALESCE((SELECT sum((x.row->>'amountVnd')::bigint) FROM jsonb_array_elements(
                    COALESCE(l.p->'lines', '[]'::jsonb) || COALESCE(l.p->'labLines', '[]'::jsonb)) x(row)), 0) END)::bigint
            FROM fin_ledger l WHERE l.action IN ('AdvanceCash', 'AdvanceTransfer', 'AdvanceApplied')
            GROUP BY l.dossier_id
            UNION ALL
            SELECT 'received', l.dossier_id, NULL::uuid, sum(CASE
                WHEN l.action IN ('AdvanceCash', 'AdvanceTransfer') THEN (l.p->>'amountVnd')::bigint
                ELSE COALESCE((SELECT sum((x.row->>'amountVnd')::bigint) FROM jsonb_array_elements(
                    COALESCE(l.p->'lines', '[]'::jsonb) || COALESCE(l.p->'labLines', '[]'::jsonb)) x(row)), 0) END)::bigint
            FROM fin_ledger l
            WHERE l.action IN ('TreatmentCashPayment', 'TreatmentTransferPayment', 'AdvanceCash', 'AdvanceTransfer')
            GROUP BY l.dossier_id
            UNION ALL
            SELECT 'forfeited', l.dossier_id, NULL::uuid, sum((l.p->>'amountVnd')::bigint)::bigint
            FROM fin_ledger l WHERE l.action = 'AdvanceForfeited' GROUP BY l.dossier_id;

            CREATE TEMP TABLE fin_new ON COMMIT DROP AS
            SELECT 'paid-activity' AS metric, p."DossierId" AS dossier_id, a."ActivityId" AS key, sum(a."AmountVnd")::bigint AS amount
            FROM "PAYMENT" p JOIN "PAYMENT_ALLOCATION" a ON a."PaymentId" = p."Id"
            JOIN "TREATMENT_DOSSIER" d ON d."Id" = p."DossierId" AND d."PatientId" = p."PatientId" AND d."BranchId" = p."BranchId"
            WHERE p."Source" = 'App' AND p."Kind" IN ('TreatmentPayment', 'AdvanceApplied') AND a."ActivityId" IS NOT NULL
            GROUP BY p."DossierId", a."ActivityId"
            UNION ALL
            SELECT 'paid-lab', p."DossierId", a."LabOrderId", sum(a."AmountVnd")::bigint
            FROM "PAYMENT" p JOIN "PAYMENT_ALLOCATION" a ON a."PaymentId" = p."Id"
            WHERE p."Source" = 'App' AND a."LabOrderId" IS NOT NULL
            GROUP BY p."DossierId", a."LabOrderId"
            UNION ALL
            SELECT 'advance-balance', p."DossierId", NULL::uuid, sum(CASE
                WHEN p."Kind" = 'AdvanceReceived' THEN p."AmountVnd" - COALESCE((SELECT sum(a."AmountVnd")
                    FROM "PAYMENT_ALLOCATION" a WHERE a."PaymentId" = p."Id" AND a."LabOrderId" IS NOT NULL), 0)
                ELSE -p."AmountVnd" END)::bigint
            FROM "PAYMENT" p WHERE p."Source" = 'App' AND p."Kind" IN ('AdvanceReceived', 'AdvanceApplied')
            GROUP BY p."DossierId"
            UNION ALL
            SELECT 'received', p."DossierId", NULL::uuid, sum(p."AmountVnd")::bigint
            FROM "PAYMENT" p WHERE p."Source" = 'App' AND p."Kind" IN ('TreatmentPayment', 'AdvanceReceived')
            GROUP BY p."DossierId"
            UNION ALL
            SELECT 'forfeited', p."DossierId", NULL::uuid, sum(p."AmountVnd")::bigint
            FROM "PAYMENT" p WHERE p."Source" = 'App' AND p."Kind" = 'AdvanceForfeited' GROUP BY p."DossierId";

            DO $verify$
            DECLARE bad text; expected bigint; actual bigint;
            BEGIN
                SELECT string_agg(diff, '; ') INTO bad FROM (
                    SELECT side || ' ' || metric || ' ' || dossier_id || COALESCE('/' || key, '') || ' = ' || amount AS diff
                    FROM (SELECT 'old' AS side, * FROM (SELECT * FROM fin_old WHERE amount <> 0
                              EXCEPT SELECT * FROM fin_new WHERE amount <> 0) o
                          UNION ALL
                          SELECT 'new', * FROM (SELECT * FROM fin_new WHERE amount <> 0
                              EXCEPT SELECT * FROM fin_old WHERE amount <> 0) n) d
                    LIMIT 20) x;
                IF bad IS NOT NULL THEN RAISE EXCEPTION 'Finance figures differ after the move: %', bad; END IF;

                SELECT count(*) INTO expected FROM fin_ledger WHERE action <> 'DossierCancelled';
                SELECT count(*) INTO actual FROM "PAYMENT" WHERE "Source" = 'App';
                IF expected <> actual THEN RAISE EXCEPTION 'Ledger rows %, payments %', expected, actual; END IF;
                SELECT count(*) INTO expected FROM fin_order;
                SELECT count(*) INTO actual FROM "PAYOS_ORDER";
                IF expected <> actual THEN RAISE EXCEPTION 'PayOS orders %, copied %', expected, actual; END IF;
                SELECT count(DISTINCT "PayloadJson"->>'orderId') INTO expected FROM "AUDIT_LOG"
                WHERE "AuditType" = 'FinancePayOsCancelled' AND "PayloadJson"->>'orderId' IN (SELECT id::text FROM fin_order);
                SELECT count(*) INTO actual FROM "PAYOS_ORDER" WHERE "CancelledAt" IS NOT NULL;
                IF expected <> actual THEN RAISE EXCEPTION 'Cancelled PayOS orders %, copied %', expected, actual; END IF;
                SELECT count(*) INTO expected FROM fin_ledger WHERE action = 'DossierCancelled';
                SELECT count(*) INTO actual FROM "COMMAND_RECEIPT"
                WHERE "ReceiptType" = 'TreatmentReceipt' AND "Command" = 'PaymentCancelDossier';
                IF expected <> actual THEN RAISE EXCEPTION 'Cancelled dossiers %, receipts %', expected, actual; END IF;
                RAISE NOTICE 'Moved % payments, % PayOS orders and % legacy payments.',
                    (SELECT count(*) FROM "PAYMENT" WHERE "Source" = 'App'), (SELECT count(*) FROM "PAYOS_ORDER"),
                    (SELECT count(*) FROM "PAYMENT" WHERE "Source" = 'Legacy');
            END $verify$;

            -- 9. The moved rows leave AUDIT_LOG. FinanceLegacyArchive stays as a cold archive that no code reads.
            DELETE FROM "AUDIT_LOG" WHERE "AuditType" IN ('FinanceLedger', 'FinancePayOsOrder', 'FinancePayOsCancelled');
            """;

        // Best effort: rebuilds the AUDIT_LOG rows the old code reads. Receipt numbers, the lab share carved out of an
        // activity and legacy payments are not restored (the archive still holds the legacy rows).
        internal const string RestoreFinanceRowsSql = """
            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At", "PatientId", "BranchId", "Target", "PayloadJson")
            SELECT o."Id", 'FinancePayOsOrder', o."Purpose", o."ActorId", o."CreatedAt", o."PatientId", o."BranchId",
                o."DossierId"::text, jsonb_build_object('id', o."Id", 'purpose', o."Purpose", 'actorId', o."ActorId",
                    'orderCode', o."OrderCode", 'amountVnd', o."AmountVnd", 'paymentLinkId', o."PaymentLinkId",
                    'qrCode', o."QrCode", 'bankBin', o."BankBin", 'accountNumber', o."AccountNumber",
                    'accountName', o."AccountName", 'expiresAt', o."ExpiresAt",
                    'lines', COALESCE((SELECT jsonb_agg(jsonb_build_object('activityId', l."ActivityId", 'amountVnd', l."AmountVnd")
                        ORDER BY l."ActivityId") FROM "PAYOS_ORDER_LINE" l WHERE l."OrderId" = o."Id" AND l."ActivityId" IS NOT NULL), '[]'::jsonb),
                    'labLines', COALESCE((SELECT jsonb_agg(jsonb_build_object('labOrderId', l."LabOrderId", 'amountVnd', l."AmountVnd")
                        ORDER BY l."LabOrderId") FROM "PAYOS_ORDER_LINE" l WHERE l."OrderId" = o."Id" AND l."LabOrderId" IS NOT NULL), '[]'::jsonb))
            FROM "PAYOS_ORDER" o;

            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At", "PatientId", "BranchId", "Target", "PayloadJson")
            SELECT gen_random_uuid(), 'FinancePayOsCancelled', o."Purpose", o."CancelledBy", o."CancelledAt", o."PatientId",
                o."BranchId", o."DossierId"::text, jsonb_build_object('orderId', o."Id", 'purpose', o."Purpose")
            FROM "PAYOS_ORDER" o WHERE o."CancelledAt" IS NOT NULL;

            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At", "PatientId", "BranchId", "Target", "PayloadJson")
            SELECT COALESCE(p."RequestKey", p."Id"), 'FinanceLedger', x.action, p."ActorId", p."RecordedAt", p."PatientId",
                p."BranchId", p."DossierId"::text, jsonb_strip_nulls(jsonb_build_object('kind', x.action, 'method', p."Method",
                    'paidOn', CASE WHEN x.action = 'TreatmentCashPayment' THEN to_char(p."PaidOn", 'YYYY-MM-DD') END,
                    'orderId', p."PayOsOrderId",
                    'amountVnd', CASE WHEN p."Kind" IN ('AdvanceReceived', 'AdvanceForfeited') THEN p."AmountVnd" END,
                    'expectedVersion', p."ExpectedVersion",
                    'reason', CASE WHEN p."Kind" = 'AdvanceForfeited' THEN p."Note" END))
                || CASE WHEN p."Kind" = 'AdvanceForfeited' THEN '{}'::jsonb ELSE jsonb_build_object(
                    'labLines', COALESCE((SELECT jsonb_agg(jsonb_build_object('labOrderId', a."LabOrderId", 'amountVnd', a."AmountVnd")
                        ORDER BY a."LabOrderId") FROM "PAYMENT_ALLOCATION" a WHERE a."PaymentId" = p."Id" AND a."LabOrderId" IS NOT NULL), '[]'::jsonb))
                    || CASE WHEN p."Kind" = 'AdvanceReceived' THEN '{}'::jsonb ELSE jsonb_build_object(
                    'lines', COALESCE((SELECT jsonb_agg(jsonb_build_object('activityId', a."ActivityId", 'amountVnd', a."AmountVnd")
                        ORDER BY a."ActivityId") FROM "PAYMENT_ALLOCATION" a WHERE a."PaymentId" = p."Id" AND a."ActivityId" IS NOT NULL), '[]'::jsonb)) END END
            FROM "PAYMENT" p
            CROSS JOIN LATERAL (SELECT CASE
                WHEN p."Kind" = 'TreatmentPayment' THEN 'Treatment' || p."Method" || 'Payment'
                WHEN p."Kind" = 'AdvanceReceived' THEN 'Advance' || p."Method"
                ELSE p."Kind" END AS action) x
            WHERE p."Source" = 'App';

            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At", "PatientId", "BranchId", "Target", "PayloadJson")
            SELECT r."RequestKey", 'FinanceLedger', 'DossierCancelled', NULLIF(r."ActorId", 0),
                COALESCE((r."ResultJson"->>'at')::timestamptz, now()), d."PatientId", d."BranchId", d."Id"::text,
                jsonb_build_object('kind', 'DossierCancelled', 'reason', r."ResultJson"->>'reason',
                    'expectedVersion', (r."ResultJson"->>'expectedVersion')::int)
            FROM "COMMAND_RECEIPT" r JOIN "TREATMENT_DOSSIER" d ON d."Id" = r."DossierId"
            WHERE r."ReceiptType" = 'TreatmentReceipt' AND r."Command" = 'PaymentCancelDossier';

            DELETE FROM "COMMAND_RECEIPT" WHERE "ReceiptType" = 'TreatmentReceipt' AND "Command" = 'PaymentCancelDossier';
            """;
    }
}

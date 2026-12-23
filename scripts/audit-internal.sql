-- psql -X -q --csv -v company_id=UUID -v month=2026-12-01 -f scripts/audit-internal.sql
\set ON_ERROR_STOP on
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL statement_timeout = '90s';
SET LOCAL TIME ZONE 'Asia/Ho_Chi_Minh';
WITH params AS (
    SELECT :'company_id'::uuid AS company_id, date_trunc('month', :'month'::date) AS start_date
), transactions AS (
    SELECT t.*, CASE WHEN t.reference_id IS NOT NULL THEN
        count(*) OVER (PARTITION BY t.company_id, t.reference_type, t.reference_id, t.transaction_type)
        ELSE 1 END AS refs
    FROM finance_transactions t JOIN params p ON t.company_id = p.company_id
    WHERE t.transaction_date >= p.start_date AND t.transaction_date < p.start_date + interval '1 month'
), journals AS (
    SELECT j.reference_id, count(*) AS copies, sum(j.total_debit) AS debit, sum(j.total_credit) AS credit
    FROM journal_entries j JOIN transactions t ON j.company_id = t.company_id AND j.reference_id = t.id
    WHERE j.reference_type = 'FinanceTransaction' AND j.status = 'Posted'
    GROUP BY j.reference_id
), bank AS (
    SELECT b.*, count(*) OVER (PARTITION BY b.company_id, b.reference_code) AS copies
    FROM se_pay_bank_transactions b JOIN params p ON b.company_id = p.company_id
    WHERE b.transaction_date_utc >= p.start_date AND b.transaction_date_utc < p.start_date + interval '1 month'
), findings AS (
    SELECT t.id, t.business_document_id, t.amount, j.debit, j.credit, issue
    FROM transactions t LEFT JOIN journals j ON j.reference_id = t.id
    LEFT JOIN business_documents d ON d.id = t.business_document_id AND d.company_id = t.company_id
    CROSS JOIN LATERAL (VALUES
        (CASE WHEN j.copies IS NULL THEN 'missing_journal' END),
        (CASE WHEN j.copies > 1 THEN 'duplicate_journal' END),
        (CASE WHEN t.amount <> j.debit OR t.amount <> j.credit THEN 'amount_mismatch' END),
        (CASE WHEN t.refs > 1 THEN 'repeated_reference' END),
        (CASE WHEN t.business_document_id IS NOT NULL AND (d.id IS NULL OR t.amount <> d.total_amount)
            THEN 'document_mismatch' END)
    ) issues(issue) WHERE issue IS NOT NULL
    UNION ALL
    SELECT s.id, s.business_document_id, s.paid_amount, NULL, NULL, 'missing_student_link'
    FROM csca_class_students s JOIN csca_classes c ON c.id = s.class_id
    JOIN params p ON c.company_id = p.company_id
    WHERE NOT c.is_deleted AND s.joined_at >= p.start_date AND s.joined_at < p.start_date + interval '1 month'
        AND (s.party_id IS NULL OR s.business_document_id IS NULL)
    UNION ALL
    SELECT id, NULL, transfer_amount, NULL, NULL, 'bank_unmatched'
    FROM bank WHERE matched_entity_id IS NULL
    UNION ALL
    SELECT id, NULL, transfer_amount, NULL, NULL, 'bank_repeated_reference'
    FROM bank WHERE copies > 1 AND nullif(trim(reference_code), '') IS NOT NULL
)
SELECT p.company_id, p.start_date::date AS month, f.* FROM findings f CROSS JOIN params p
ORDER BY f.issue, f.id;
COMMIT;

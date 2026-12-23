-- Synthetic, for a fresh isolated database only. No production identifiers.
CREATE TABLE finance_transactions (id uuid PRIMARY KEY, company_id uuid, business_document_id uuid,
    amount numeric, transaction_date timestamptz, reference_type text, reference_id uuid, transaction_type text);
CREATE TABLE business_documents (id uuid PRIMARY KEY, company_id uuid, total_amount numeric);
CREATE TABLE journal_entries (company_id uuid, reference_id uuid, reference_type text, status text,
    total_debit numeric, total_credit numeric);
CREATE TABLE csca_classes (id uuid PRIMARY KEY, company_id uuid, is_deleted boolean, tuition_fee numeric);
CREATE TABLE csca_class_students (id uuid, class_id uuid, paid_amount numeric, joined_at timestamptz,
    party_id uuid, business_document_id uuid, discount_amount numeric);
CREATE TABLE monthly_closings (company_id uuid, year int, month int, is_locked boolean);
CREATE TABLE teacher_sessions (teacher_id uuid, class_id uuid, amount numeric);
CREATE TABLE se_pay_bank_transactions (reference_code text, transfer_amount numeric, matched_entity_id uuid,
    id uuid DEFAULT gen_random_uuid(), company_id uuid DEFAULT '11111111-1111-1111-1111-111111111111',
    transaction_date_utc timestamptz DEFAULT '2026-12-02 10:00+07');
SET TIME ZONE 'Asia/Ho_Chi_Minh';
\set org '11111111-1111-1111-1111-111111111111'
INSERT INTO monthly_closings VALUES (:'org',2026,11,true), (:'org',2026,12,false);
INSERT INTO csca_classes SELECT md5(i::text)::uuid, :'org', false, 1000000 FROM generate_series(1,2) i;
INSERT INTO teacher_sessions SELECT md5('teacher')::uuid, id, 200000 FROM csca_classes;
INSERT INTO business_documents VALUES (md5('doc')::uuid, :'org', 500000);
INSERT INTO csca_class_students VALUES
    (md5('A')::uuid, md5('1')::uuid, 500000, '2026-11-30', md5('party')::uuid, md5('doc')::uuid, 100000),
    (md5('B')::uuid, md5('2')::uuid, 0, '2026-12-01', NULL, NULL, 0);
-- Two receipts and a refund. Net 500000. Second receipt has a stale journal, refund has none.
INSERT INTO finance_transactions VALUES
    (md5('first')::uuid, :'org', NULL, 300000, '2026-11-30 23:59', 'Receipt', md5('r1')::uuid, 'Income'),
    (md5('second')::uuid, :'org', NULL, 300000, '2026-12-01 00:00', 'Receipt', md5('r2')::uuid, 'Income'),
    (md5('refund')::uuid, :'org', NULL, 100000, '2026-12-02', 'Refund', md5('r3')::uuid, 'Expense');
INSERT INTO journal_entries SELECT company_id,id,'FinanceTransaction','Posted',amount,amount
    FROM finance_transactions WHERE id = md5('first')::uuid;
INSERT INTO journal_entries VALUES (:'org',md5('second')::uuid,'FinanceTransaction','Posted',200000,200000);
INSERT INTO se_pay_bank_transactions VALUES ('r2',300000,md5('second')::uuid),
    ('r2',300000,NULL), ('unmatched',123000,NULL);

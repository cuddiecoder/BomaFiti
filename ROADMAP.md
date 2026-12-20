# BomaFiti Production Roadmap

This roadmap combines the Silky property management demo, its screenshots, the customer requirements, and a source-level review of BomaFiti. It extends the existing ASP.NET Core and PostgreSQL architecture rather than replacing it.

## Product context

The target operation has approximately 375 mixed units, residential and short-stay accommodation, water supply operations in a separate system, different recurring charges, staff assigned by block, and owners who need remote financial visibility. The demo highlighted a property setup flow, property and unit billing, portfolio dashboards, imports, role-specific access, maintenance, expenses, and owner reporting. Some capabilities (bank integration, USSD, visitor management, short stays) were described but not demonstrated and require discovery before commitment.

## Existing BomaFiti foundation

BomaFiti already supports companies and staff, properties and units, tenants and leases, deposits, water readings and bills, rent invoices, charge types and assignments, payment recording and allocation, reminders, reports, tenant access, scheduled billing, and M-Pesa/SMS/email/WhatsApp workflows. Property data already includes address, county, town, and an active flag. The implementation should build on these models and the existing company/property authorization boundaries.

## Phase 1 — Billing and reconciliation

1. Add explicit per-lease recurring billing plans for rent, service charge, parking, and other charges, with frequency, effective dates, scopes, invoice preview, and audit history. Keep metered water usage-based. Issued invoices must remain immutable snapshots of the charges billed at the time.
2. Support property → block → unit → lease structure. Apply charge rules at company, property, block, unit, or lease scope with documented precedence and a preview of affected invoices.
3. Make scheduled billing runs reviewable with expected totals, eligible leases, skips, exceptions, and safe retry behavior.
4. Import bank statements (CSV/Excel) with column mapping, preview, validation, matching by transaction reference/amount/date/tenant/unit, and an exception queue for unmatched, ambiguous, or duplicate rows. Keep corrections auditable and transaction references unique.
5. Add a reconciliation workspace for imported, matched, unmatched, duplicate, and exceptional transactions. Do not present unreconciled values as settled cash.
6. Evaluate direct bank integration after confirming the customer's bank and available API. Handle duplicate, delayed, and reversed bank events; retain review where tenant allocation is uncertain. Preserve the existing M-Pesa and water PayBill arrangement.

## Phase 2 — Financial visibility and operations

1. Add expenses tied to property/block/category, supplier, date, amount, evidence, and approval history.
2. Expand owner/manager reports for billed versus collected amounts, arrears, credits, occupancy, vacancies, expenses, and net operating results by property and period. Document dashboard formulas and allow authorized drill-down.
3. Align dashboard cards, alerts, filters, trends, and quick actions with decisions managers need to make; reports and dashboard totals must use the same definitions.
4. Support configurable review of invoice voids/credits and expenses, with an audit trail of submission, approval, rejection, and edits.

## Phase 3 — Roles and operations

1. Add landlord, property manager, caretaker, and security role capabilities using existing Identity, permissions, and property access controls. Scope each role to assigned properties/blocks and verify authorization on direct URLs, reports, exports, and writes.
2. Add maintenance requests linked to properties/units with description, photos, priority, assignment, status updates, cost, and role-appropriate visibility.
3. Extend the tenant portal with statements, invoices, payment history, lease documents, and maintenance requests. Add landlord reporting access with property-scoped authorization.
4. Consider USSD only after its required user actions, expected volume, cost, and support process are defined.

## Phase 4 — Property setup and media

1. Create a guided property flow: details/type/purpose; address/location; default pricing/charges; contacts/staff; images.
2. Retain address/county/town fields and add optional coordinates so a map pin can be set or updated later.
3. Support multiple labeled property and unit photos. Validate image content and size; use managed object storage in production and permission-controlled access.
4. Add property types based on the pilot's real needs and lifecycle states such as pending, active, and dormant. Archive records rather than deleting financial history.

## Phase 5 — Integrations and additional property types

1. Define system-of-record, identifiers, correction handling, and duplicate behavior before synchronizing water readings, charges, or payment references with the separate water system. Keep BomaFiti usable if integration is unavailable.
2. Discover whether hotel/short-stay units need bookings, availability, nightly pricing, and guest turnover in the first rollout. Keep this separate from recurring leases if requirements justify a distinct workflow.
3. Discover visitor management needs before committing to implementation.

## Production foundation (all phases)

- Add automated coverage for tenant/property isolation, billing calculations, duplicate prevention, payment matching, and permissions.
- Make billing, imports, callbacks, and payment operations safe to retry and resilient to app restarts.
- Use durable background processing and shared session storage where multiple app instances are used.
- Add CI checks, health monitoring, structured logs, database backup/restore procedures, and a documented migration/rollback process.
- Audit financial changes, access changes, approvals, and reconciliation decisions. Protect secrets and avoid logging credentials or unnecessary tenant data.

## Website alignment

Align BomaFiti's public marketing site with the Trustline site's shared brand system: navigation, typography, spacing, buttons, cards, section transitions, footer, responsive behavior, and animation style. Keep property-specific content and visuals. Link the marketing sites clearly while keeping the public page separate from the signed-in application. The Trustline repository is a separate project; this roadmap does not authorize editing it.

## Pilot sequence

1. Billing plans and block structure.
2. Statement import and reconciliation.
3. Owner reporting and expenses.
4. Role-specific access and maintenance.
5. Property setup, location, and media.
6. Bank/water integrations and short-stay/USSD discovery.

Pilot acceptance should use representative residential and short-stay records, varied charge rules, realistic statement files, assigned caretaker/landlord accounts, and a property count/volume close to the customer's expected deployment.

## Implementation status

The first implementation slice is implemented in the BomaFiti codebase:

- Added property type, purpose, lifecycle, and coordinate fields; blocks; unit-to-block assignment; and property image records with authenticated upload/view/delete actions.
- Added recurring charge effective months, block-level charge assignments, lease-level monthly billing setup, and closest-scope override/exclusion rules.
- Added per-lease choices for rent and water billing, defaulting existing leases to both enabled so prior invoice behavior is preserved.
- Added company-scoped maintenance requests, assignment/status/cost tracking, plus property expenses with owner approval and paid status.
- Added role-title suggestions while retaining explicit permission and property-access assignment as the authorization source.
- Added a bank CSV import flow with column mapping, bounded parsing, preview, explicit tenant matching, ambiguity-safe reference matching, and server-side validation before payments are recorded through the existing payment service.
- Added unit tests for recurring charge scope, exclusions, effective periods, and quoted/multiline CSV parsing.
- Aligned BomaFiti's public navigation with Trustline's light header treatment while retaining the BomaFiti property palette and content.
- Expanded the public site with dedicated property portfolio, rental billing, water billing, and operations pages; added responsive navigation, deeper internal links, canonical/social metadata, structured breadcrumbs, an optimized social preview image, and public-only sitemap/robots routes.

This is a pilot foundation, not a production certification. The bank flow imports statement rows as payments; it does not yet maintain a separate bank transaction ledger or a durable unmatched/duplicate exception queue. Direct bank and water integrations require provider/customer discovery and credentials. Owner/caretaker/security permission presets, receipt attachments and complete expense-to-reporting integration, maintenance photos and tenant submission, short-stay booking, expanded portfolio financial reporting, and further marketing-site refinements remain subsequent roadmap work. Run an end-to-end pilot with representative records and actual sanitized bank exports before production rollout.

## Remaining release gates

1. Complete a security review of authorization, tenant/property isolation, upload handling, and financial approval flows; add integration coverage for those boundaries.
2. Reconcile bank imports against statements using a durable import batch and exception workflow, including reversals, split payments, ambiguous references, and duplicate-file retries.
3. Complete audit history and reporting for expense approval/payment, invoice changes, and property access grants.
4. Validate recurring billing and metered water against real leases, proration rules, month boundaries, timezone behavior, and invoice retry scenarios.
5. Confirm backups/restores, migration recovery, shared media storage, monitoring/alerting, and CI deployment behavior for the target hosting setup.
6. Finish the user acceptance checklist in `END_TO_END_TESTING.md` with the approximately 375-unit pilot dataset before enabling live collections.

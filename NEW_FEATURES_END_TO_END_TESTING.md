# Boma Fiti New Features — Local End-to-End Test Guide

This guide is for manually checking the recent property, billing, operations, access, bank-import, and public-site work in a local Boma Fiti environment. It is written for a tester using the browser; follow the steps in order and record any difference from the expected result.

> **Use a disposable local database or restorable copy.** Do not run this with real tenant data or against production. The bank CSV example below is a simulation: it records an internal payment and does not verify money at a bank. Do not trigger live M-Pesa, bank, SMS, WhatsApp, or email delivery during this test.

## 1. What was added

| Area | What changed | What to check |
|---|---|---|
| Property setup | Property type, purpose, lifecycle status, address, county/town, optional latitude/longitude, blocks, and private property images. | Details save and display; blocks and units stay attached to the right property; authorized company users can view uploaded images. |
| Recurring billing | Charge rules can be assigned at company, property, block, unit, or lease scope. Rules support monthly/quarterly frequency and effective months. The narrowest active rule wins. | Property defaults, narrower overrides, lease exclusions, and date boundaries produce the expected next invoice. |
| Lease billing choices | A lease can include or exclude monthly rent and metered water, and can enable/override recurring charges for that tenant. Existing leases default to rent and water enabled. | The selected lease choices are saved; a lease-level override/exclusion affects future invoices without rewriting issued invoices. |
| Maintenance | Company-scoped requests can target a property and optionally a unit, be assigned to staff, and move through statuses with estimated/final cost. | Request, assignment, status changes, and costs remain attached to the correct property/company. |
| Property expenses | Expenses can be recorded against a property and optional block. They start pending owner approval, can be approved/rejected, and approved expenses can be marked paid. | Only the owner can review/mark paid; invalid property/block combinations are rejected. |
| Staff access | Job-title suggestions include Landlord, Property Manager, Caretaker, Security, and Accountant. Property grants and module Read/Write permissions are still the actual access controls. | Staff sees only granted properties/modules; manually changing a URL does not grant access. |
| Bank CSV import | CSV upload, column mapping, transaction preview, tenant matching, row validation, and posting through the existing payment service. | Valid simulated rows post; bad rows and duplicate references are rejected; no bank API call is made. This is a payment import flow, not a durable bank-ledger exception queue. |
| Public website | Dedicated product pages for portfolio management, rental billing, water billing, and property operations; refreshed page openings; more demo links; a redesigned contact/demo form and Jadala Place map; SEO canonical and sitemap routes. | Public pages load without signing in, demo links preselect the demo request, and sitemap/robots are served. |

## 2. Before you start

- [ ] Confirm the app is running locally at `http://localhost:5188` and was restarted after the latest build so it loads the current views and CSS.
- [ ] Confirm the configured PostgreSQL database is local/disposable and reachable. If the app reports a connection error for `localhost:5432`, fix local database configuration/startup before continuing.
- [ ] Use a test company you control. If you do not have one, create one through the local platform-owner onboarding flow. Use a clear test prefix such as `E2E NEW` in names.
- [ ] Keep test email/phone values non-deliverable unless you have explicitly configured a test mailbox/number you control. Leave external delivery integrations disabled for this pass.
- [ ] Do not use a real M-Pesa reference, real bank export, live SMS, or real payment. The CSV step below is synthetic and its posted record is only an internal test payment.
- [ ] Note the test company name, user roles, property IDs/names, invoice IDs, and any error text. Do not record passwords, SMTP credentials, or provider secrets in this file or screenshots.

### Suggested small test data set

Create one test property with three units and three test leases. This is enough to exercise default charges, a block override, a lease-specific override, exclusions, water selection, roles, maintenance, expenses, and reconciliation without creating a large data set.

| Item | Test value |
|---|---|
| Property | `E2E NEW – Kilimani Court` |
| Type / purpose | Apartment / Long-term rental |
| Location | Nairobi County, Kilimani; enter a plausible address and optional valid coordinates |
| Blocks | `Block A`, `Block B` |
| Units | `A-01` in Block A, `A-02` in Block A, `B-01` in Block B |
| Tenants | `E2E Tenant One`, `E2E Tenant Two`, `E2E Tenant Three` |
| Rent | KSh 20,000 per month for each lease |
| Service charge | KSh 3,000 property default; KSh 3,500 for Block A; optionally KSh 3,200 for A-01 lease |
| Parking | KSh 1,000 monthly for A-01 only |
| Water | KSh 30 per unit; test at least one lease with water enabled and one with water disabled |

Use a fresh month that has not already been invoiced for these leases. If invoices already exist, choose a different period or use a fresh local database; existing issued invoices are intentionally not changed by later billing setup edits.

## 3. Property details, blocks, and images

1. Sign in as the test company owner and open **Boma → Properties → New property**.
2. Create `E2E NEW – Kilimani Court` with the suggested type, purpose, pending status, address, county, town, and optional latitude/longitude.
3. Save the property. Open its edit/details page and verify all entered values remain present. Change the lifecycle from Pending to Active and save.
4. From the property list, choose **Blocks**. Add `Block A` and `Block B`. Confirm both appear once and the unit counts begin at zero.
5. Add three unit records using the property’s units screen. Assign A-01/A-02 to Block A and B-01 to Block B. Confirm each unit’s block is correct when editing/viewing it.
6. Open **Images** for the property and upload a small local JPEG or PNG under 3 MB with a caption such as `E2E exterior`. Confirm the image and caption appear. If practical, try a file over 3 MB and verify it is rejected.
7. Open the image as another authorized user in the same company. Confirm access works. Later, repeat with a user from another company and confirm the image is not accessible.

**Expected:** the property keeps its own type, purpose, status, location, and coordinates; blocks are unique within it; units retain their block links; accepted images display only to authorized company users.

## 4. Unit types, tenants, and leases

1. Open **Boma → Unit Types** and create a test type such as `E2E Standard` with a default rent of KSh 20,000 per month.
2. Open **Boma → Units** for the test property and add A-01, A-02, and B-01 as Vacant units. Select the new unit type, assign A-01/A-02 to Block A and B-01 to Block B, and leave the rent override blank.
3. Confirm each unit uses the KSh 20,000 type default and shows the correct property/block. The unit number/account reference must be unique within the company.
4. Open **Boma → Tenants** and create the three clearly marked E2E tenants. Avoid real contact data or notification delivery.
5. Open **Boma → Leases → New lease** and create one lease per tenant/unit. Use a valid start date, billing day 1, and a test deposit such as KSh 20,000. Confirm the selected unit is vacant before assigning it.
6. Reopen each lease detail. Verify the correct tenant, unit, property, monthly rent, and active status. Confirm the three units now show occupied.

**Expected:** a lease links exactly one tenant to its unit; the unit’s default rent is used unless an override is entered; property and block context is retained.

## 5. Staff titles, module permissions, and property scoping

1. As owner, open **Dashboard → Team → Add Staff**.
2. Add a test staff account with job title **Caretaker** (or choose Property Manager/Security), select only `E2E NEW – Kilimani Court`, and grant only the modules/actions needed for the following checks. Use an email/phone you control if the app sends invitations or OTPs.
3. Save and sign in as this staff user in a separate browser profile. Confirm the job title is shown and the assigned property is available.
4. If the staff user has maintenance access, create or update a maintenance request as in the next section. Confirm an ungranted finance/administration module is hidden or denied.
5. If a second test property/company exists, confirm it is not listed. Copy its URL while signed in as the restricted user and try opening it directly; the server must deny access or return not found.
6. As owner, use **Manage Access** to remove the staff user’s write permission for one module or revoke the property grant. Repeat the relevant action/direct URL check and confirm it is denied.

**Expected:** a job title is descriptive. Read/Write module grants and property grants determine actual permissions; changing or guessing a URL does not bypass them.

## 6. Recurring charge rules and per-lease billing choices

1. Open **Boma → Charge Types**. Create or reuse test charge types **Service charge** and **Parking**. Use a fresh test period.
2. Assign **Service charge** to the test property for KSh 3,000 Monthly. Set an effective start month and leave the end month blank.
3. Assign the same charge type to **Block A** for KSh 3,500 Monthly. The assignment form should allow one target at a time; selecting Block A should clear other targets.
4. Assign **Parking** to unit A-01 for KSh 1,000 Monthly. Do not assign it to the other units.
5. Open each lease’s detail and choose **Monthly bill setup**:
   - A-01: rent on, water on, service charge on at KSh 3,200 (lease override), parking on at KSh 1,000.
   - A-02: rent on, water off, service charge off (lease exclusion over the Block A default).
   - B-01: rent on, water on, service charge on at KSh 3,000 (property default).
6. Save each setup. Reopen the setup and confirm choices, amounts, and applicable scope are retained.
7. Open **Boma → Water rates → New rate** (or use **Meter Readings → Set a rate**). Select the test property, set KSh 30 per unit, and choose an effective date before the readings you plan to bill. Do not change a company-wide production rate.
8. Open **Boma → Meter Readings**, choose the test property and reading month, and save an opening reading for A-01 and B-01. For the next month, enter a larger current reading for both. Do not record a water reading for A-02 because its lease has water billing disabled.
9. Water use for a reading month is normally billed on the following month’s rent invoice. Preview that following invoice period and check the amounts/tenants. If preview does not expose a breakdown, issue only the three test invoices and inspect each detail.

**Expected charge outcomes before water:**

- A-01: KSh 20,000 rent + KSh 3,200 service + KSh 1,000 parking.
- A-02: KSh 20,000 rent; no service charge because of the lease exclusion; no water because it is disabled.
- B-01: KSh 20,000 rent + KSh 3,000 service.
- Water is calculated only for leases with water enabled and readings for that period.

10. Change a recurring rule’s effective end month and inspect a later-period preview. Confirm the charge applies only within its effective date window.
11. After issuing an invoice, change a charge amount or lease selection and reopen the already issued invoice. Confirm its original amount remains unchanged; only a later unissued period should use the new setup.
12. Run invoice generation again for the same period only if the screen’s existing-invoice behavior is clear. Confirm it does not create duplicate invoices; if it warns that invoices already exist, cancel and record that outcome.

## 7. Maintenance request lifecycle

1. Open **Boma → Maintenance → New request**.
2. Create `E2E NEW – leaking kitchen tap` against the test property and unit A-01. Add a short description and choose a normal priority.
3. Confirm the request appears in the maintenance list with Submitted status and the correct property/unit.
4. As owner/manager, assign the request to the test caretaker, enter an estimated cost (for example KSh 1,200), and save. Confirm the status moves to Assigned when an assignee is selected.
5. Move it to In Progress, then Completed. Enter a final cost (for example KSh 1,000). Confirm completed status, assignee, and costs remain visible after reload.
6. Create one request for a shared area with no unit. Confirm the request is property-scoped and its unit is shown as shared/property-wide.

**Expected:** records stay within the company, unit/property mismatch is rejected, negative costs are rejected, and status/assignment updates persist.

## 8. Expense approval and payment status

1. Open **Boma → Expenses → Record expense** and submit an expense for Block A, such as `E2E NEW – pump service`, category Repairs, amount KSh 2,500, with a test supplier name and a non-future date.
2. Confirm it appears as **PendingApproval** and contributes to the pending approval count.
3. As the owner, approve it. Confirm it moves to Approved and the approved/unpaid total updates.
4. Mark the approved expense Paid. Confirm the paid total updates and the row shows Paid.
5. Create a second small test expense and reject it. Confirm rejected expenses do not expose a Mark paid action.
6. Attempt the review URL/action as a non-owner if you have a separate user session. Confirm it is denied.
7. If practical, submit an expense whose block belongs to a different property and verify the server rejects the mismatch.

**Expected:** only the owner can approve/reject or mark paid; an expense must be approved before it can be marked paid; property/block and company boundaries are enforced.

## 9. Bank CSV import using synthetic values only

This path posts records through the existing payment service. Use unique test references and a disposable database. Do not import a real bank statement.

1. Open **Boma → Payments → Bank statement import** (the route is under the Boma area’s Bank Reconciliation controller).
2. Create a local CSV file with this content, replacing the date with today or an earlier date if today has passed:

```csv
Transaction Date,Credit,Reference,Account Reference,Payer
2026-12-20,5000,E2E-NEW-BANK-001,A-01,E2E Sample Payer
```

3. Upload the file. On **Map statement columns**, map Transaction date, Credit amount, Bank transaction reference, Unit/account reference, and Payer to the matching columns.
4. Select/confirm the matched tenant for unit A-01 in the preview. Verify the row shows the expected date, KSh 5,000, reference, and tenant.
5. Post the selected payment. Confirm the result reports one posted payment and that the payment appears in the test tenant’s payment history/receipt and reduces the right balance.
6. Start a second import with a malformed date, zero/negative amount, empty reference, future date, and duplicate reference within one CSV. Confirm invalid rows are flagged and not posted.
7. Attempt to post the same external reference again using a fresh CSV. Confirm the payment service rejects a duplicate rather than crediting the tenant twice.
8. Confirm the payment method is Bank and no bank login/API or real transfer occurred. Keep all records clearly labeled E2E; do not describe this as a bank-confirmed settlement.

## 10. Public website and demo request

Open these pages signed out and verify they load and the page-specific content/layout is present:

- `/` — homepage and primary **Book a Demo** CTA.
- `/property-management-software` — property portfolio design.
- `/rental-billing` — itemized billing design.
- `/water-billing` — water-reading design.
- `/property-operations` — maintenance/expense design.
- `/contact?intent=demo#demo-request` — demo form with **Book a product demo** selected and the Jadala Place map/directions.
- `/robots.txt` and `/sitemap.xml` — public SEO files; sitemap should include the four product pages and contact page.

For each product page check: the Boma Fiti header/footer, consistent brand-blue details, distinct hero/preview, readable mobile layout, primary CTA, page title/description, canonical URL, and no signed-in-only data. At a narrow browser width, ensure there is no horizontal page overflow and the main CTA/form remains usable.

For the demo form:

1. Open the demo URL from the header, homepage, and each product page. Confirm every CTA reaches the same form and selects **Book a product demo**.
2. Submit empty/invalid form values and confirm browser/server validation points out required name, valid email, inquiry type, and message length. Do not enter real personal data for this test.
3. Verify office text names Jadala Place, Ngong Lane/off Ngong Road, Kilimani, Nairobi, and that the map/directions open the same destination.
4. **Do not submit a successful demo request until SMTP is confirmed to route to an authorized test mailbox.** A valid submission sends an email to `info@trustlinecyber.co.ke`; this guide does not authorize sending a test message to that external inbox. Once the email owner confirms a safe test route, submit one clearly labeled `E2E TEST – do not action` request and confirm the success/error state.

## 11. Final acceptance record

Complete this section after testing:

| Check | Pass / Fail / Blocked | Notes / record ID |
|---|---|---|
| Property metadata, lifecycle, coordinates |  |  |
| Blocks and unit-to-block assignments |  |  |
| Image upload, size validation, company access |  |  |
| Staff job title and permission/property scoping |  |  |
| Property/block/unit/lease charge precedence |  |  |
| Lease rent/water choices and charge exclusion |  |  |
| Invoice preview/calculation and prior invoice immutability |  |  |
| Maintenance assignment/status/cost lifecycle |  |  |
| Expense pending/approve/reject/paid workflow |  |  |
| Synthetic bank CSV map/preview/post/duplicate checks |  |  |
| Public page routes, mobile layout, sitemap/robots |  |  |
| Demo form validation and safe email route |  |  |

Do not push or deploy until failed/blocking items have been reviewed and the changes have passed the appropriate automated tests and local acceptance checks. Keep this file updated with actual results rather than marking unrun items as passed.

## Known scope limits to keep in mind

- Job titles are labels/suggestions. They do not automatically create caretaker, landlord, or security permission presets.
- Coordinates are optional fields; this setup does not provide address geocoding or an interactive pin picker.
- Bank CSV import records confirmed rows as payments. It is not a live bank API connection or a durable import-batch/exception-ledger workflow.
- Maintenance requests currently support staff-created requests; tenant-submitted maintenance and photo attachments are not part of this slice.
- The public demo form requests a follow-up. It does not reserve a calendar slot automatically.
- Property media storage is currently application-managed. Confirm durable/shared storage and backup behavior before a multi-instance production deployment.

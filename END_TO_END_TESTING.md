# Boma Fiti End-to-End Test Plan

This is a manual local test of two landlord companies, property access, water readings, November and December invoices, simulated payments, invoice notices, and arrears reminders. Run it against a disposable local database before pushing changes to GitHub.

## Test setup and safety

- [ ] Start the app at `http://localhost:5188` and confirm you are using a local test database or a restorable copy. Take a database backup before creating test records. These records include invoices and payments and should not be created in production.
- [ ] In `appsettings.Development.json`, set `Advanta:UseSandbox` to `true` for the first pass, then restart the app. This runs the send, campaign, balance, and log workflows without contacting Advanta or sending SMS. The current Development setting is `false`, so check it before testing.
- [ ] Configure each test company’s SMS account with non-empty test credentials while sandbox mode is on. Do not copy real API keys into this document or source control.
- [ ] Disable invoice and payment email and WhatsApp notices for the first pass, unless those integrations point to mailboxes and numbers you control. Leave SMS enabled to test the sandbox send pipeline.
- [ ] Record test payments using **Cash** or **Other**, with a note such as `E2E simulation only; no money received`. This only creates an internal payment record; it does not move real money. Do not use M-Pesa reconciliation or submit a real M-Pesa reference.
- [ ] For a live delivery check after the sandbox pass, set `Advanta:UseSandbox` to `false`, restart, verify each company’s real SMS provider credentials, and send one message to a phone number you own and can receive messages on. Live SMS uses provider credits. Do not use numbers belonging to someone else.

Use clearly marked test values throughout. Example email addresses can use `example.test`; phone numbers must be real numbers under your control if you want to test live delivery. Keep any one-time passwords and credentials out of this file.

## Test case 1: Owner registers two landlord companies

Sign in as the platform owner and open **Companies → Onboard a New Company**.

Create these two separate companies, each with a different owner email and an owner-controlled phone number:

| Company | Suggested slug | Suggested owner email |
| --- | --- | --- |
| E2E November Realty A | `e2e-november-a` | `owner-a@example.test` |
| E2E November Realty B | `e2e-november-b` | `owner-b@example.test` |

- [ ] Both company registrations complete and show their owner sign-in details once.
- [ ] Sign in as Owner A in a private browser window. The sidebar and header show **E2E November Realty A**.
- [ ] Sign in as Owner B in a separate private window. The sidebar and header show **E2E November Realty B**.
- [ ] Confirm neither owner sees the other company’s properties, tenants, invoices, SMS settings, or logs.

## Test case 2: Each landlord configures the company and SMS account

Repeat these steps separately while signed in as each landlord owner:

- [ ] Open **Company profile** and set the company contact details and help phone. Use a help phone you control for the test.
- [ ] Open **Company SMS settings** and choose the test provider. For sandbox testing, enter non-empty test credentials and the test sender ID required by the form. Save and run the balance check.
- [ ] Confirm the SMS account and sender ID are scoped to this company. Saving Company A’s account must not change Company B’s provider or credentials.
- [ ] Open **Billing & notices**. Set rent due day to `1`, minimum days to pay to `3`, and Billing run time to a suitable local time.
- [ ] Keep SMS invoice notices and SMS payment receipts enabled. Turn off email and WhatsApp unless you have intentionally configured test destinations for them.
- [ ] Leave M-Pesa reconciliation off. All payment cases below are manual simulations.

There is no single global “billing starts on” field. For this test, the lease starts on **1 November 2026**, and the invoice screen’s month selectors create the November and December billing periods.

## Test case 3: Add properties, unit types, units, tenants, and leases

Create two properties under each company, with five occupied units and five tenants per company. This gives both companies enough records to test recipient filtering and company isolation.

| Company | Properties | Units per property | Total tenants and leases |
| --- | --- | ---: | ---: |
| E2E November Realty A | `E2E A Riverside`, `E2E A Annex` | 3 and 2 | 5 |
| E2E November Realty B | `E2E B Green`, `E2E B Park` | 3 and 2 | 5 |

For each company:

- [ ] Create unit types such as **Bedsitter** (KES 9,000 monthly) and **One bedroom** (KES 15,000 monthly).
- [ ] Create five units across the two properties. Use unique unit numbers such as `E2E-A-01` through `E2E-A-05` and `E2E-B-01` through `E2E-B-05`.
- [ ] Create five tenants with distinct test names, for example `E2E A Tenant 01` through `E2E A Tenant 05`. Use phone numbers you own/control for any SMS test. Do not use generated or unassigned phone numbers for live delivery.
- [ ] Create one lease per tenant and unit. Set each lease start date to **1 November 2026**, billing day to **1**, and a reasonable deposit. Confirm all five units become occupied.
- [ ] Confirm the tenant list and lease detail show the correct company, property, unit, rent, and start date.

Optional property-access check:

- [ ] Add a staff user under Company A with access limited to `E2E A Riverside`.
- [ ] Sign in as that staff user. They should see Company A and only the property they were granted. If testing a multi-property manager, grant both Company A properties and confirm the property switcher only lists those two.
- [ ] Confirm Company B and ungranted properties cannot be opened by changing a URL manually.

## Test case 4: Set water rates and enter readings

The November rent invoice uses October water usage; the December rent invoice uses November water usage. Enter a September opening reading first so October usage has a previous meter value.

For each property, set a water rate of **KES 30 per unit**, effective **1 October 2026**. A company-wide rate is also acceptable if both properties use the same rate.

For each occupied unit, enter these readings from **Meter Readings**. Keep the values below 100 units and increasing to avoid the first-reading review threshold.

| Reading month | Example current value for unit 01 | Purpose |
| --- | ---: | --- |
| September 2026 | 100 | Opening baseline; not charged |
| October 2026 | 108 | 8 units of October use |
| November 2026 | 117 | 9 units of November use |

Use a consistent pattern for the other units, for example baselines `200, 300, 400, 500`, then add `9, 10, 11, 12` in October and `10, 11, 12, 13` in November.

- [ ] Save September readings with **no previous reading**. Confirm they are marked as opening readings and consume zero units.
- [ ] Save October readings dated **31 October 2026**. Confirm consumption equals current minus September baseline.
- [ ] Save November readings dated **30 November 2026**. Confirm consumption equals current minus October reading.
- [ ] Review **All readings** and confirm property, unit, tenant, month, previous/current value, consumption, and calculated water charge are correct.
- [ ] Confirm there are no flagged readings before issuing invoices.

Expected water charges at KES 30 per unit: the example unit’s October charge is **KES 240** (8 × 30); its November charge is **KES 270** (9 × 30).

## Test case 5: Issue the November and December invoices

Issue invoices property by property using **Properties → Issue invoices**. The month selectors are important:

| Rent invoice month | Water reading month |
| --- | --- |
| November 2026 | October 2026 |
| December 2026 | November 2026 |

For each property:

- [ ] Preview **November 2026** rent with **October 2026** water. Confirm each property invoices only its active leases; the two properties together should total five invoices for the company. Vacant units are skipped.
- [ ] Select **Issue all eligible invoices**. Confirm the November invoice count matches the eligible active leases.
- [ ] Open **Invoices**, filter to November 2026, and verify rent, October water consumption, rate, total, due date, and unpaid status.
- [ ] Repeat for **December 2026** rent and **November 2026** water. Verify the two properties together total five December invoices, with no duplicate November invoices.
- [ ] Confirm rerunning invoice generation skips existing invoices rather than creating duplicates.
- [ ] In **Billing & notices**, use **Run now** to exercise the current-month billing run and notice workflow. Since this is a November/December historical test, manually issue November using the period selector; Run now uses the current billing period.

The app clamps a backdated invoice’s due date so the tenant still receives the configured minimum time to pay. Because this test is run after November/December 2026, historical invoices will have the actual local test issue date and may not retain a November due date. The period and usage month should still be November and October/November as selected.

### Optional standalone water-bill path

The normal invoice path includes water on the rent invoice. To test a separately sent water bill as well, use one test unit before issuing its November invoice:

- [ ] From **All readings**, send the October water bill by SMS in sandbox mode.
- [ ] Confirm the standalone WaterBill and notice appear in the reading and payment records.
- [ ] Issue that unit’s November invoice. Confirm the separate water charge is linked and not charged twice.
- [ ] Use **Water bills** allocation in the payment test below to pay that water bill separately.

Do not send a standalone bill for a reading already billed on an invoice; the screen only offers the separate send action for readings that are not already invoiced.

## Test case 6: Send invoice notices and verify SMS records

- [ ] In **Billing & notices**, confirm SMS invoices are enabled. Keep email and WhatsApp disabled unless they are intentionally pointed to test destinations.
- [ ] In **Invoices**, filter to November 2026, select outstanding invoices, select **Resend SMS**, and submit. This sends/records the invoice notices without resending email.
- [ ] Confirm the page reports sent, failed, and skipped counts. Open **Communications → SMS Logs** and the campaign details; verify the sender, recipient, message body, status, and company are correct.
- [ ] Repeat for December invoices, preferably with a smaller selection first.
- [ ] In sandbox mode, the campaign should be recorded as sandbox accepted without contacting the mobile network. For the live delivery check, use one invoice and one phone you own after switching sandbox off.
- [ ] Confirm Company A’s messages appear only in Company A’s logs and Company B’s messages only in Company B’s logs.

## Test case 7: Simulate payments without moving money

Use **Payments → Record payment**. Choose **Cash** or **Other**, never M-Pesa or an online payment flow. Add the note `E2E simulation only; no money received`.

For each company:

- [ ] Record a partial payment against one November invoice using **Rent and other charges**. Confirm the invoice changes to partially paid and its outstanding balance decreases by the exact amount.
- [ ] Record the remaining balance for a different invoice. Confirm its status changes to paid and its balance becomes zero.
- [ ] If you created a standalone water bill, record a simulated payment with **Water bills** allocation. Confirm the water balance decreases and the rent invoice is unchanged.
- [ ] Record one **Combined** payment against a test lease with both water and rent due. Confirm allocations apply oldest first and any excess is shown as tenant credit.
- [ ] Check the payment record, receipt, invoice detail, tenant balance, and payment allocation lines.
- [ ] If receipt SMS is enabled, confirm sandbox receipt records are created. A live receipt check must only use a number you own.
- [ ] Optionally reverse one simulated payment with reason `E2E simulation reversal`; confirm balances return to their prior values and the audit trail records the reversal.

These are internal records in the local test database. No cash is collected and no payment processor should be contacted.

## Test case 8: Send arrears reminders

Open **Communications → Arrears reminders** for each landlord company.

- [ ] Select **All properties**, **All house types**, **All tenants**, and minimum arrears `0`. The preview should include tenants with outstanding issued or partially paid invoices, not paid invoices.
- [ ] Verify the preview replaces `{{name}}`, `{{hseno}}`, `{{rentamount}}`, `{{waterbill}}`, `{{totalbalance}}`, `{{property}}`, `{{month}}`, and `{{helpline}}` with the right tenant/property values.
- [ ] Select one property and one house type. Confirm the preview and recipient count narrow to that property/type.
- [ ] Select **Former tenants** (or open the existing `status=ended` link) and confirm only former tenants with outstanding invoices are included.
- [ ] Send to one controlled test recipient first. In sandbox, confirm the campaign and reminder log record the attempt without a real SMS. In live mode, use only a number you own.
- [ ] Send the full company test set only after the single-recipient result is correct. Check the SMS campaign detail, recipient statuses, and Recent sent-message log.
- [ ] Confirm Company B cannot view or send Company A’s reminders and vice versa.

## Test case 9: Two-company and billing acceptance checks

- [ ] Each company has five tenants, five active leases, five occupied units, October/November readings, November/December invoices, and separate SMS accounts.
- [ ] All invoice and water totals match the rates and readings. Payments change only the selected company’s balances.
- [ ] Paid tenants no longer appear in arrears reminders. Partially paid and unpaid tenants remain if their invoice balance meets the minimum arrears filter.
- [ ] SMS campaigns and logs retain recipient-level statuses. Failed SMS should show a useful error and remain visible in logs.
- [ ] Landlord and staff property access remains scoped correctly. Direct URL edits do not expose another company’s data.
- [ ] The platform owner dashboard shows landlord subscription/account status only; it does not show tenant rental collections as SaaS revenue.
- [ ] `dotnet build` succeeds and the relevant test suite passes before the change is considered ready for GitHub.

## Finish the test safely

- [ ] Save screenshots, invoice numbers, campaign IDs, and any failure messages. Do not include credentials or full phone numbers in screenshots shared outside the test team.
- [ ] If this was run on a copied local database, restore the pre-test backup when finished. Otherwise, keep the records clearly named `E2E` and do not treat the simulated Cash/Other payments as real receipts.
- [ ] Restore any temporary sandbox/provider setting to the intended local value. Keep the live-send setting off unless you are deliberately testing live delivery to your own number.
- [ ] Do not push until the account-isolation, invoice, water, payment simulation, reminder, and SMS checks above pass.

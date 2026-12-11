# Boma Fiti monthly billing

The app now has:

- `BomaBillingRun` — one row per company per month, with a unique index so the
  run cannot execute twice.
- `BomaInvoiceNotice` — one row per invoice per channel, with a unique index so
  an invoice is never sent twice.
- `IBomaBillingRunService` — generates invoices for every active lease and then
  sends the notices.
- `POST /internal/boma/billing/run` — protected by `X-Billing-Token`.
- **Billing Settings → Run billing now** for a manual run.

## 1. Apply the migration

```powershell
cd D:\repos\trustline-platform\BomaFiti
dotnet ef database update --context BomaDbContext
```

## 2. Set the shared token

Use a random value with at least 32 characters. Keep it out of source control.

On the IIS site, set:

```text
Boma__BillingToken = <the token>
```

On the server, set the same value for the scheduled task:

```powershell
[Environment]::SetEnvironmentVariable("BOMA_BILLING_TOKEN", "<the token>", "Machine")
```

Recycle the app pool after changing the app setting.

## 3. Register the task

Run in elevated PowerShell on the IIS server:

```powershell
cd C:\repos\trustline-platform\BomaFiti\Deploy
.\Register-BomaBillingTask.ps1
```

The script requires the Windows server timezone to be East Africa Time and
creates a monthly task on day 1 at **08:00 EAT**. Check or set it in elevated
PowerShell before registering the task:

```powershell
Get-TimeZone
Set-TimeZone -Id 'E. Africa Standard Time'
```

`-Time` is the server-wide Windows trigger. The time shown in each company's
Billing Settings is stored separately, so keep it aligned with the task time.

Check the registered task without running it:

```powershell
Get-ScheduledTaskInfo -TaskName 'Boma Fiti Billing' |
  Select-Object TaskName, NextRunTime, LastRunTime, LastTaskResult
```

`Boma Fiti Billing` performs a real run. Do not start it as a test. Use the
script directly for a December preview; this does not create invoices or send
notices:

```powershell
Set-Location 'C:\repos\trustline-platform\BomaFiti\Deploy'
.\BomaBillingTask.ps1 -Mode preview -Month 2026-12
Get-Content 'C:\BomaLogs\billing-*.log' -Tail 30
```

To test Task Scheduler's `SYSTEM` account, register and run a one-off preview
task. It uses the same machine token and log folder as the monthly task:

```powershell
$testDate = Get-Date -Format 'yyyy-MM-dd'
$testTime = (Get-Date).AddMinutes(2).ToString('HH:mm')
$testName = "Boma Fiti Billing TEST $testDate preview"

.\Register-BomaBillingTask.ps1 -TestDate $testDate -TestTime $testTime `
  -TestMode preview -TestMonth 2026-12
Start-ScheduledTask -TaskName $testName
Start-Sleep -Seconds 20
Get-ScheduledTaskInfo -TaskName $testName |
  Select-Object TaskName, LastRunTime, LastTaskResult
Unregister-ScheduledTask -TaskName $testName -Confirm:$false
```

The preview endpoint reports lease and invoice counts but does not run invoice
generation. `probe` sends a deliberately wrong token and expects HTTP 401; it
checks reachability and token rejection, not whether the real billing token
works. `run` is the only task mode that creates invoices and sends enabled
notices.

## 4. Settings before the first run

In **Boma Fiti → Billing Settings**:

- Set the rent due day and minimum days to pay.
- Leave **Send SMS** and **Send email** on only if the payment lines are filled.
- Fill the short SMS payment line and the full email payment instructions.
- Make sure the company SMS account has a sender ID and enough units.
- Make sure tenants have phone/email where they should be notified.

## 5. What the run does

For every active lease:

- creates the month’s invoice (rent, water, recurring charges, pending mid-month charges);
- skips an invoice that already exists for that lease/month;
- sends SMS and email where enabled and contact details exist;
- records every success/failure in `InvoiceNotices` and the run summary.

A notification failure never rolls back an invoice. Re-running the task is safe:
existing invoices are skipped and `(InvoiceId, Channel)` prevents a second send.
The billing script reads `BOMA_BILLING_TOKEN` from the machine environment,
uses HTTPS/TLS 1.2, writes to `C:\BomaLogs\billing-yyyyMMdd.log`, and returns a
nonzero exit code if the run or notices fail. The monthly task runs as `SYSTEM`,
starts on day 1 at the configured EAT time, starts if a scheduled run was
missed, ignores overlapping starts, and retries task failures three times at
ten-minute intervals.

## Water timing

The invoice generator takes water readings dated on or before the **1st** of
the month. If your meter reader enters a reading during the 1st after 08:00, it
will be picked up on the next invoice. Either date the reading the last day of
the previous month, or move the scheduled run later with `-Time` and change the
Billing Settings run time to match.

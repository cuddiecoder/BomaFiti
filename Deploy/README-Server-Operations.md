# Server health checks and scheduled jobs

This guide covers the daily server report and the Boma monthly billing task on
the Windows server. The Boma scripts are in this repository. On the production
server, the health-check task action points to
`C:\Scripts\health\Daily-HealthCheck.ps1`; that script is not currently
checked in here.

## Find the daily health-check script

The server's task action runs `powershell.exe` with
`-File C:\Scripts\health\Daily-HealthCheck.ps1`, as `SYSTEM` with highest
privileges. Its reported start time is **05:30 EAT**. The task registration
and health script live on the server, outside this repository.

Read the script locally on the server to see its exact checks and thresholds:

```powershell
Get-Content -LiteralPath 'C:\Scripts\health\Daily-HealthCheck.ps1'
```

Before moving that script into Git, check it for passwords, API keys, tokens,
email addresses, and other environment-specific values. Move secrets to a
protected environment setting rather than committing them.

To recheck the task command, full trigger, account, and most recent result:

```powershell
$healthTask = Get-ScheduledTask -TaskName 'Trustline Daily Health Check'
$healthTask | Select-Object TaskName, TaskPath, State
$healthTask.Actions | Format-List Execute, Arguments, WorkingDirectory
$healthTask.Triggers | Format-List Enabled, StartBoundary, Repetition
$healthTask.Principal | Format-List UserId, LogonType, RunLevel
Get-ScheduledTaskInfo -TaskName 'Trustline Daily Health Check' |
  Select-Object LastRunTime, NextRunTime, LastTaskResult
```

The health report shared so far shows checks for Windows events, ASP.NET
failures, scheduled tasks, updates, services, uptime, IIS, databases, websites,
TLS certificates, DNS, mail connectivity, firewall settings, and sign-in
activity.
That list comes from the report output; the source code is needed to explain
its exact thresholds and data collection.

Rerun the report after confirming the task action is the expected health check:

```powershell
Start-ScheduledTask -TaskName 'Trustline Daily Health Check'
Start-Sleep -Seconds 60
Get-ScheduledTaskInfo -TaskName 'Trustline Daily Health Check' |
  Select-Object LastRunTime, NextRunTime, LastTaskResult
```

Find the output or email destination in the script's arguments and source. A
result of `0` means the script process completed; read the report itself to see
which checks passed or need attention.

## Improve the morning report

- Keep the health script in source control, with its task-registration script
  and a short description of its inputs, thresholds, output, and exit codes.
- Report recent errors separately from older historical events. Include a few
  sample event IDs and times, but don't treat every rejected public TLS
  handshake as an app failure.
- Classify services by expected behavior. `InventorySvc` may stop after its
  work; Hyper-V Guest Service Interface is optional and used for host-to-guest
  file copying. A generic “automatic but stopped” rule creates false alarms.
- Measure both the first request and subsequent warm requests. Show the
  response code and repeated timings so cold starts don't look like persistent
  site slowness.
- Check each real task's `LastTaskResult`, next run, and recent log output.
  Keep preview tasks separate from tasks that create invoices or send messages.
- Check Windows Update status and database backup age, and link each warning to
  a concrete next step. Keep secrets, connection strings, and personal data out
  of the report.

## Open Windows Update

From an interactive PowerShell window on Windows Server with Desktop
Experience, open the update page with:

```powershell
Start-Process 'ms-settings:windowsupdate'
```

For Server Core, run `sconfig`, choose `6` for **Install updates**, then `1`
for **All quality updates**. Review the list and choose `A` to install all
applicable quality updates. Schedule any required restart for a maintenance
window. [Microsoft's SConfig guide](https://learn.microsoft.com/en-us/windows-server/administration/server-core/server-core-sconfig)
documents these options.

## What the Boma billing scripts do

### `Register-BomaBillingTask.ps1`

Run this script in elevated PowerShell on the IIS server. It checks that the
server timezone is `E. Africa Standard Time`, then registers the monthly
`Boma Fiti Billing` task as `SYSTEM`. By default, the task runs on day 1 at
08:00 EAT. `-Time` changes that server-wide trigger. Company Billing Settings
stores a time separately, so keep the company setting aligned with the task.

The task starts when a scheduled time was missed, ignores overlapping runs,
and retries task failures three times at ten-minute intervals. Check its
registration without triggering a bill:

```powershell
Get-ScheduledTaskInfo -TaskName 'Boma Fiti Billing' |
  Select-Object NextRunTime, LastRunTime, LastTaskResult
```

### `BomaBillingTask.ps1`

Task Scheduler calls this script. It reads the billing token from the machine
environment variable `BOMA_BILLING_TOKEN`, posts to the HTTPS app endpoint,
and logs to `C:\BomaLogs\billing-yyyyMMdd.log`. It sets TLS 1.2 for Windows
PowerShell 5.1. It retries network and server failures up to three attempts.

The modes have different effects:

| Mode | What it does | Creates invoices or sends notices? |
| --- | --- | --- |
| `probe` | Sends a deliberately invalid token and expects HTTP 401. Checks reachability and token rejection. | No |
| `preview` | Calls the read-only preview endpoint for a selected month. Reports active leases, existing invoices, and notice settings. | No |
| `run` | Calls the protected billing endpoint for the current EAT month. Generates invoices and sends enabled notices. | **Yes** |

Safe December preview:

```powershell
Set-Location 'C:\repos\trustline-platform\BomaFiti\Deploy'
.\BomaBillingTask.ps1 -Mode preview -Month 2026-12
```

The monthly `run` is idempotent for invoice creation and notice delivery: an
existing invoice is skipped, and a sent notice isn't sent a second time on a
retry. Failed invoices or notices produce a nonzero script result and are
recorded in the run summary and log.

See [README-BomaBilling.md](README-BomaBilling.md) for token setup, billing
settings, testing, and water-reading timing.

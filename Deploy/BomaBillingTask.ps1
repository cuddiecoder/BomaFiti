<#
.SYNOPSIS
    Calls the Boma billing endpoint from Task Scheduler and logs the result.

.PARAMETER Mode
    run      Real billing: creates invoices and sends SMS and email.
    preview  A dry run: shows what would be billed. Nothing is saved or sent.
    probe    Checks the connection with a deliberately WRONG token. Nothing is billed.

.PARAMETER Month
    Optional, like 2026-12. Run uses the current month; preview uses next month.

.PARAMETER CompanyId
    Optional. Limits the call to one company.

The token is read from the machine environment variable BOMA_BILLING_TOKEN.
Every call is logged to C:\BomaLogs\billing-yyyyMMdd.log.

Exit codes: 0 fine, 2 no token set, 3 the call failed, 4 probe found a problem,
5 the run finished but some invoices or notices failed.
#>
param(
    [ValidateSet('run', 'preview', 'probe')]
    [string]$Mode = 'run',
    [string]$Month = '',
    [int]$CompanyId = 0,
    [string]$BaseUrl = 'https://app.trustlinecyber.co.ke',
    [string]$LogDir = 'C:\BomaLogs'
)

$ErrorActionPreference = 'Stop'

# Windows PowerShell 5.1 may offer only old TLS versions, and the site needs TLS 1.2.
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$logFile = Join-Path $LogDir ('billing-{0:yyyyMMdd}.log' -f (Get-Date))

function Write-Log {
    param([string]$Text)
    $line = '{0:yyyy-MM-dd HH:mm:ss}  {1}' -f (Get-Date), $Text
    Add-Content -Path $logFile -Value $line
    Write-Output $line
}

function Get-HttpStatus {
    param($ErrorRecord)
    if ($ErrorRecord.Exception.Response) { return [int]$ErrorRecord.Exception.Response.StatusCode }
    return 0
}

if ($Mode -eq 'preview' -and [string]::IsNullOrWhiteSpace($Month)) {
    $Month = (Get-Date).AddMonths(1).ToString('yyyy-MM')
}

$endpoint = if ($Mode -eq 'preview') { 'preview' } else { 'run' }
$query = @()
if ($Month) { $query += "month=$Month" }
if ($CompanyId -gt 0) { $query += "companyId=$CompanyId" }
$uri = "$BaseUrl/internal/boma/billing/$endpoint"
if ($query.Count -gt 0) { $uri += '?' + ($query -join '&') }

# ---------------------------------------------------------------- probe
if ($Mode -eq 'probe') {
    $wrongToken = 'probe-wrong-token-' + [guid]::NewGuid().ToString('N')
    Write-Log "PROBE: sending a deliberately wrong token to $uri. Billing cannot run."

    try {
        $r = Invoke-WebRequest -Method Post -Uri $uri -Headers @{ 'X-Billing-Token' = $wrongToken } `
            -Body '{}' -ContentType 'application/json' -UseBasicParsing -TimeoutSec 60
        Write-Log "PROBLEM: the server ACCEPTED a wrong token (HTTP $([int]$r.StatusCode)). Do not continue."
        exit 4
    }
    catch {
        $status = Get-HttpStatus $_
        if ($status -eq 401) {
            Write-Log 'OK: the app answers over HTTPS and rejects a wrong token (HTTP 401).'
            exit 0
        }
        elseif ($status -eq 503) {
            Write-Log 'PROBLEM: HTTP 503. The app is running but has no billing token. Set Boma__BillingToken, then run iisreset.'
            exit 4
        }
        elseif ($status -in 301, 302, 307, 308) {
            Write-Log "PROBLEM: HTTP $status. The address is being redirected. Use the https:// address."
            exit 4
        }
        elseif ($status -in 404, 405) {
            Write-Log "PROBLEM: HTTP $status. The billing address is not found on this app. Is the latest version published?"
            exit 4
        }
        else {
            Write-Log "PROBLEM: could not reach the app (HTTP $status). $($_.Exception.Message)"
            exit 4
        }
    }
}

# ---------------------------------------------------------------- run / preview
$token = [Environment]::GetEnvironmentVariable('BOMA_BILLING_TOKEN', 'Machine')
if ([string]::IsNullOrWhiteSpace($token)) {
    Write-Log 'FAILED: BOMA_BILLING_TOKEN is not set at machine level.'
    exit 2
}

Write-Log "START $Mode : $uri"

$attempt = 0
while ($true) {
    $attempt++

    try {
        $response = Invoke-WebRequest -Method Post -Uri $uri -Headers @{ 'X-Billing-Token' = $token } `
            -Body '{}' -ContentType 'application/json' -UseBasicParsing -TimeoutSec 1200

        Write-Log "HTTP $([int]$response.StatusCode)"
        Write-Log $response.Content

        if ($Mode -eq 'run') {
            $problems = 0
            try {
                $payload = $response.Content | ConvertFrom-Json
                $summaries = @($payload.results)
                $problems = @($summaries | Where-Object { $_.failed -gt 0 -or $_.noticesFailed -gt 0 }).Count
                if ($summaries.Count -eq 0) {
                    Write-Log 'The billing endpoint returned no company summaries.'
                    exit 5
                }
            }
            catch {
                Write-Log "Could not read the summary: $($_.Exception.Message)"
            }

            if ($problems -gt 0) {
                Write-Log "FINISHED WITH PROBLEMS: $problems company run(s) had failed invoices or notices. Read the summary above."
                exit 5
            }
        }

        Write-Log 'DONE.'
        exit 0
    }
    catch {
        $status = Get-HttpStatus $_
        Write-Log "Attempt $attempt failed (HTTP $status): $($_.Exception.Message)"

        # A 4xx answer will not fix itself. Only network trouble and server errors are retried.
        if (($status -ge 400 -and $status -lt 500) -or $attempt -ge 3) {
            Write-Log 'GIVING UP.'
            exit 3
        }

        Start-Sleep -Seconds 60
    }
}

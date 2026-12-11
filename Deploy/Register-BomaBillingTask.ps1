<#
.SYNOPSIS
    Registers the Boma billing tasks in Task Scheduler. Run it in an ELEVATED PowerShell.

.EXAMPLE
    .\Register-BomaBillingTask.ps1
        The monthly task: day 1 of every month at 08:00 server time.

.EXAMPLE
    .\Register-BomaBillingTask.ps1 -TestDate 2026-11-06 -TestMode preview -TestMonth 2026-12
        A one-off preview tomorrow at 08:00. Nothing is saved and nothing is sent.

.EXAMPLE
    .\Register-BomaBillingTask.ps1 -TestDate 2026-11-06 -TestMode run -TestCompanyId 5
        A one-off REAL run for one company only. Use it with test data.
#>
param(
    [string]$ScriptPath = 'C:\repos\trustline-platform\BomaFiti\Deploy\BomaBillingTask.ps1',
    [string]$TaskName = 'Boma Fiti Billing',
    [string]$Time = '08:00',
    [string]$TestDate = '',
    [string]$TestTime = '08:00',
    [ValidateSet('preview', 'probe', 'run')]
    [string]$TestMode = 'preview',
    [string]$TestMonth = '',
    [int]$TestCompanyId = 0
)

$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$isAdmin = ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { throw 'Run this in an elevated PowerShell (Run as administrator).' }

$timeZone = Get-TimeZone
if ($timeZone.Id -ne 'E. Africa Standard Time') {
    throw "The server timezone is '$($timeZone.Id)'. Set it to East Africa Time first with: Set-TimeZone -Id 'E. Africa Standard Time'"
}

if (-not (Test-Path $ScriptPath)) { throw "The billing script was not found at $ScriptPath" }

# ------------------------------------------------------------ one-off test task
if ($TestDate -ne '') {
    if ($TestMode -eq 'run' -and $TestCompanyId -le 0) {
        throw 'A real test run must name one company with -TestCompanyId, so it cannot bill everyone by mistake.'
    }

    $testArguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$ScriptPath`" -Mode $TestMode"
    if ($TestMonth -ne '') { $testArguments += " -Month $TestMonth" }
    if ($TestCompanyId -gt 0) { $testArguments += " -CompanyId $TestCompanyId" }

    $when = [datetime]::ParseExact("$TestDate $TestTime", 'yyyy-MM-dd HH:mm', $null)
    $testName = "$TaskName TEST $TestDate $TestMode"

    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $testArguments
    $trigger = New-ScheduledTaskTrigger -Once -At $when
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew `
        -ExecutionTimeLimit (New-TimeSpan -Minutes 30)
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest

    Register-ScheduledTask -TaskName $testName -Action $action -Trigger $trigger `
        -Settings $settings -Principal $principal -Force | Out-Null

    Write-Output "Registered the one-off test task: $testName"
    Get-ScheduledTask -TaskName $testName | Get-ScheduledTaskInfo | Select-Object TaskName, NextRunTime
    Write-Output "Run it by hand now with:  Start-ScheduledTask -TaskName '$testName'"
    return
}

# ------------------------------------------------------------ the monthly task
# Windows PowerShell cannot build a monthly trigger with a cmdlet, so the task is
# defined as XML. It starts on day 1 of every month, runs once a missed start is
# possible (StartWhenAvailable), and tries again every 10 minutes, three times,
# if the script fails.
$arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$ScriptPath`" -Mode run"
$escapedArguments = [System.Security.SecurityElement]::Escape($arguments)
$startBoundary = '{0:yyyy-MM-dd}T{1}:00' -f (Get-Date), $Time

$xml = @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>Boma Fiti monthly billing: creates the invoices and sends the notices on the 1st.</Description>
  </RegistrationInfo>
  <Triggers>
    <CalendarTrigger>
      <StartBoundary>$startBoundary</StartBoundary>
      <Enabled>true</Enabled>
      <ScheduleByMonth>
        <DaysOfMonth>
          <Day>1</Day>
        </DaysOfMonth>
        <Months>
          <January /><February /><March /><April /><May /><June />
          <July /><August /><September /><October /><November /><December />
        </Months>
      </ScheduleByMonth>
    </CalendarTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>S-1-5-18</UserId>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <ExecutionTimeLimit>PT30M</ExecutionTimeLimit>
    <Priority>7</Priority>
    <RestartOnFailure>
      <Interval>PT10M</Interval>
      <Count>3</Count>
    </RestartOnFailure>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>powershell.exe</Command>
      <Arguments>$escapedArguments</Arguments>
    </Exec>
  </Actions>
</Task>
"@

Register-ScheduledTask -TaskName $TaskName -Xml $xml -Force | Out-Null

Write-Output "Registered the monthly task: $TaskName"
Get-ScheduledTask -TaskName $TaskName | Get-ScheduledTaskInfo | Select-Object TaskName, NextRunTime

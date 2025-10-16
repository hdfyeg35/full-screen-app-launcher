# toggle-autostart.ps1
# Toggle a Scheduled Task that auto-starts FullscreenLauncher at user logon.
# - NO DELAY.
# - Uses your registration line:
#   Register-ScheduledTask -TaskName $task -Action $action -Trigger $trigger -Settings $settings -RunLevel Limited -Description '...' -Force
# - Reads status first (no admin), then prompts, then elevates only if needed.
# - Elevated run writes a result file; parent waits and prints the outcome.
# - ASCII output; both windows pause so you can see results.

param(
    [switch]$Elevated,
    [ValidateSet('register','unregister')] [string]$Mode,
    [string]$ResultFile,
    [string]$ExePath
)

$ErrorActionPreference = 'Stop'

# --- Config ---
$TaskName    = 'FullscreenLauncher (FSE AutoStart)'
$Description = 'Auto-launch FullscreenLauncher inside Xbox Full-screen Experience'
$ExeFileName = 'FullscreenLauncher.exe'

function Pause-End([string]$msg = "Press any key to exit...") {
    Write-Host ""
    Write-Host $msg
    [void][System.Console]::ReadKey($true)
}

function Press-AnyKey([string]$prompt) {
    Write-Host ""
    Write-Host $prompt
    Write-Host "(Press any key to continue, or Ctrl+C to cancel.)"
    [void][System.Console]::ReadKey($true)
}

function Is-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $p  = New-Object Security.Principal.WindowsPrincipal($id)
    return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-TaskIfExists([string]$name) {
    try { return Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue } catch { return $null }
}

# ----- Your exact register flow (NO DELAY, no principal) -----
function Do-Register([string]$exePath) {
    $action  = New-ScheduledTaskAction -Execute $exePath
    $trigger = New-ScheduledTaskTrigger -AtLogOn  # NO delay line

    $settings = New-ScheduledTaskSettingsSet `
      -StartWhenAvailable `
      -AllowStartIfOnBatteries `
      -DontStopIfGoingOnBatteries `
      -ExecutionTimeLimit (New-TimeSpan -Minutes 5)

    Register-ScheduledTask -TaskName $TaskName `
      -Action $action `
      -Trigger $trigger `
      -Settings $settings `
      -RunLevel Limited `
      -Description $Description `
      -Force | Out-Null
}

function Do-Unregister() {
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
}

# ---------- Elevated worker ----------
if ($Elevated -and $Mode) {
    try {
        if ($Mode -eq 'register') {
            if (-not $ExePath -or -not (Test-Path -LiteralPath $ExePath)) {
                $msg = "ERROR: EXE not found at: $ExePath"
                if ($ResultFile) { [IO.File]::WriteAllText($ResultFile, $msg) }
                Write-Host $msg
                Pause-End
                exit 1
            }
            Do-Register -exePath $ExePath
            $msg = "SUCCESS: Registered '$TaskName' (EXE: $ExePath)"
            if ($ResultFile) { [IO.File]::WriteAllText($ResultFile, $msg) }
            Write-Host $msg
            Pause-End
            exit 0
        } else {
            Do-Unregister
            $msg = "SUCCESS: Unregistered '$TaskName'"
            if ($ResultFile) { [IO.File]::WriteAllText($ResultFile, $msg) }
            Write-Host $msg
            Pause-End
            exit 0
        }
    } catch {
        $msg = "ERROR: $($_.Exception.Message)"
        if ($ResultFile) { [IO.File]::WriteAllText($ResultFile, $msg) }
        Write-Host $msg
        Pause-End
        exit 1
    }
}

# ---------- Parent (non-elevated) ----------
# 1) Status first
$task = Get-TaskIfExists -name $TaskName
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$defaultExe = Join-Path $scriptDir $ExeFileName

if ($null -ne $task) {
    Write-Host "Status: REGISTERED ($TaskName)"
    Write-Host "Action: UNREGISTER"
    Press-AnyKey "Proceed to UNREGISTER?"
    $desiredMode = 'unregister'
    $needExe     = $false
} else {
    Write-Host "Status: NOT REGISTERED ($TaskName)"
    Write-Host "Action: REGISTER"
    if (-not (Test-Path -LiteralPath $defaultExe)) {
        Write-Host ""
        Write-Host "Cannot register: '$ExeFileName' not found next to this script."
        Write-Host "Expected here:"
        Write-Host "  $defaultExe"
        Pause-End
        exit 1
    }
    Write-Host ""
    Write-Host "Will REGISTER to launch at user logon:"
    Write-Host "  EXE  : $defaultExe"
    Press-AnyKey "Proceed to REGISTER?"
    $desiredMode = 'register'
    $needExe     = $true
}

# 2) If already admin, do it here
if (Is-Admin) {
    try {
        if ($desiredMode -eq 'register') {
            Do-Register -exePath $defaultExe
            Write-Host ""
            Write-Host "SUCCESS: Registered '$TaskName'"
            Pause-End
            exit 0
        } else {
            Do-Unregister
            Write-Host ""
            Write-Host "SUCCESS: Unregistered '$TaskName'"
            Pause-End
            exit 0
        }
    } catch {
        Write-Host ""
        Write-Host "ERROR: $($_.Exception.Message)"
        Pause-End
        exit 1
    }
}

# 3) Not admin: relaunch elevated with explicit mode and a result file; wait and show the result
$psPath   = (Get-Process -Id $PID).Path
$tempFile = Join-Path $env:TEMP ("FL_autostart_" + [Guid]::NewGuid().ToString() + ".txt")

$argList = @(
    '-ExecutionPolicy','Bypass',
    '-NoExit',
    '-File', "`"$($MyInvocation.MyCommand.Path)`"",
    '--elevated',
    '--mode', $desiredMode,
    '--resultfile', "`"$tempFile`""
)
if ($needExe) { $argList += @('--exepath', "`"$defaultExe`"") }

Write-Host ""
Write-Host "Administrator privileges are required. Launching elevated PowerShell... (a UAC prompt may appear)"
try {
    $child = Start-Process -FilePath $psPath -ArgumentList $argList -Verb RunAs -PassThru
    if ($null -eq $child) {
        Write-Host "Failed to start elevated PowerShell."
        Pause-End
        exit 1
    }
    $child.WaitForExit()
} catch {
    Write-Host "Elevation failed or was cancelled: $($_.Exception.Message)"
    Pause-End
    exit 1
}

if (Test-Path -LiteralPath $tempFile) {
    $res = Get-Content -LiteralPath $tempFile -ErrorAction SilentlyContinue | Out-String
    Remove-Item -LiteralPath $tempFile -ErrorAction SilentlyContinue
    Write-Host ""
    Write-Host "Elevated result:"
    Write-Host $res.Trim()
} else {
    Write-Host ""
    Write-Host "No result file produced by elevated session. Check the elevated window output."
}

Pause-End
exit 0

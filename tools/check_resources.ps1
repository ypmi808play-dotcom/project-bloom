<#
.SYNOPSIS
  PROJECT BLOOM resource check. Run before any heavy task
  (LLM inference, Unity launch/build, image generation).

.DESCRIPTION
  Read-only. Reports free RAM, VRAM, disk space, loaded Ollama models and
  known heavy processes (possibly from other projects), then gives a verdict.
  It never stops or changes any process.

  Exit code: 0 = OK, 1 = insufficient resources or busy (do not start).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\check_resources.ps1 -RequiredRamGB 4 -RequiredVramGB 6
#>
param(
    [double]$RequiredRamGB  = 4,
    [double]$RequiredVramGB = 0,
    [double]$MinFreeCGB     = 20,
    [double]$MinFreeDGB     = 50,
    [switch]$AllowBusy      # proceed even if heavy processes from other projects are running
)

$ErrorActionPreference = 'Continue'
$problems = New-Object System.Collections.Generic.List[string]
$warnings = New-Object System.Collections.Generic.List[string]

Write-Host "=== PROJECT BLOOM resource check  $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ==="

# --- RAM ---
$os = Get-CimInstance Win32_OperatingSystem
$ramFree  = [math]::Round($os.FreePhysicalMemory / 1MB, 1)
$ramTotal = [math]::Round($os.TotalVisibleMemorySize / 1MB, 1)
Write-Host ("RAM   : {0} GB free / {1} GB (required {2} GB)" -f $ramFree, $ramTotal, $RequiredRamGB)
if ($ramFree -lt $RequiredRamGB) { $problems.Add("RAM free $ramFree GB < required $RequiredRamGB GB") }

# --- VRAM ---
$smi = Get-Command nvidia-smi -ErrorAction SilentlyContinue
if ($smi) {
    $line = (& nvidia-smi --query-gpu=name,memory.used,memory.total,utilization.gpu --format=csv,noheader,nounits | Select-Object -First 1)
    $parts = $line.Split(',') | ForEach-Object { $_.Trim() }
    $vUsed = [math]::Round([double]$parts[1] / 1024, 1)
    $vTotal = [math]::Round([double]$parts[2] / 1024, 1)
    $vFree = [math]::Round($vTotal - $vUsed, 1)
    Write-Host ("VRAM  : {0} GB free / {1} GB on {2} (GPU util {3}%, required {4} GB)" -f $vFree, $vTotal, $parts[0], $parts[3], $RequiredVramGB)
    if ($vFree -lt $RequiredVramGB) { $problems.Add("VRAM free $vFree GB < required $RequiredVramGB GB") }
} else {
    $warnings.Add("nvidia-smi not found; VRAM not checked")
}

# --- Disk ---
foreach ($d in @(@{N='C'; Min=$MinFreeCGB}, @{N='D'; Min=$MinFreeDGB})) {
    $drv = Get-PSDrive -Name $d.N -PSProvider FileSystem -ErrorAction SilentlyContinue
    if ($drv) {
        $free = [math]::Round($drv.Free / 1GB, 1)
        Write-Host ("Disk {0}: {1} GB free (minimum {2} GB)" -f $d.N, $free, $d.Min)
        if ($free -lt $d.Min) { $problems.Add("Drive $($d.N): free $free GB < minimum $($d.Min) GB") }
    }
}

# --- Ollama loaded models ---
$ollama = Get-Command ollama -ErrorAction SilentlyContinue
if ($ollama) {
    $ps = & ollama ps 2>$null | Select-Object -Skip 1 | Where-Object { $_.Trim() -ne '' }
    if ($ps) {
        Write-Host "Ollama: loaded models"
        $ps | ForEach-Object { Write-Host "        $_" }
        $warnings.Add("Ollama has loaded model(s); they may belong to another project")
    } else {
        Write-Host "Ollama: no model loaded"
    }
}

# --- Heavy processes (possibly other projects) ---
$heavyNames = 'blender','Unity','ComfyUI','LM Studio','lms','Hunyuan','python','pythonw','ffmpeg'
$heavy = Get-Process -ErrorAction SilentlyContinue |
    Where-Object { $n = $_.Name; ($heavyNames | Where-Object { $n -like "$_*" }) } |
    Where-Object { $_.WorkingSet64 -gt 300MB -or $_.Name -like 'blender*' -or $_.Name -like 'Unity*' }
if ($heavy) {
    Write-Host "Heavy processes running:"
    foreach ($p in $heavy) {
        $cmd = ''
        try { $cmd = (Get-CimInstance Win32_Process -Filter "ProcessId=$($p.Id)").CommandLine } catch {}
        if ($cmd -and $cmd.Length -gt 140) { $cmd = $cmd.Substring(0,140) + '...' }
        Write-Host ("        {0} (pid {1}, {2} MB) {3}" -f $p.Name, $p.Id, [math]::Round($p.WorkingSet64/1MB), $cmd)
    }
    if (-not $AllowBusy) { $problems.Add("Heavy processes are running (other projects?). Use -AllowBusy only with user approval") }
} else {
    Write-Host "Heavy processes: none"
}

# --- Verdict ---
foreach ($w in $warnings) { Write-Host "WARN  : $w" }
if ($problems.Count -gt 0) {
    foreach ($p in $problems) { Write-Host "NG    : $p" }
    Write-Host "RESULT: NOT OK - do not start heavy work. Report to the user and wait. Do not stop other projects' processes."
    exit 1
}
Write-Host "RESULT: OK"
exit 0

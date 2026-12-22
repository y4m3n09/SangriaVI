<#
.SYNOPSIS
    Analiza un log de SangriaVI (por defecto el play-*.log más reciente) para medir FPS, draws y timing de GPU.
.PARAMETER Log
    Ruta al fichero de log. Si se omite, toma el play-*.log más reciente en %LOCALAPPDATA%\SangriaVI\logs.
#>
param(
    [string]$Log
)

if (-not $Log) {
    $logDir = Join-Path $env:LOCALAPPDATA 'SangriaVI\logs'
    $latest = Get-ChildItem (Join-Path $logDir 'play-*.log') -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if (-not $latest) {
        Write-Error "No se encontraron ficheros play-*.log en $logDir"
        return
    }
    $Log = $latest.FullName
}

if (-not (Test-Path $Log)) {
    Write-Error "No existe el fichero de log: $Log"
    return
}

Write-Host "=== ANALISIS DE LOG: $Log ===" -ForegroundColor Cyan

# (a) Mediana de ms/frame y draws/frame de los frames del mundo 3D (> 1000 draws)
$msList = New-Object System.Collections.Generic.List[double]
$drawsList = New-Object System.Collections.Generic.List[double]

Get-Content $Log | ForEach-Object {
    if ($_ -match '([0-9]+(?:\.[0-9]+)?)\s+fps,\s+([0-9]+(?:\.[0-9]+)?)\s+ms/frame\s+\(.*?\),\s+([0-9]+)\s+draws/frame') {
        $ms = [double]$Matches[2]
        $draws = [double]$Matches[3]
        if ($draws -gt 1000) {
            $msList.Add($ms)
            $drawsList.Add($draws)
        }
    }
}

function Get-Median([System.Collections.Generic.List[double]]$values) {
    if ($values.Count -eq 0) { return $null }
    $sorted = $values.ToArray() | Sort-Object
    $n = $sorted.Count
    if ($n % 2 -eq 1) {
        return $sorted[[int](($n - 1) / 2)]
    } else {
        return ($sorted[($n / 2) - 1] + $sorted[$n / 2]) / 2.0
    }
}

Write-Host "`n--- (a) Rendimiento en mundo 3D (> 1000 draws/frame) ---" -ForegroundColor Yellow
if ($msList.Count -gt 0) {
    $medMs = Get-Median $msList
    $medDraws = Get-Median $drawsList
    $fpsEst = if ($medMs -gt 0) { 1000.0 / $medMs } else { 0 }
    Write-Host ("Muestras 3D     : {0}" -f $msList.Count)
    Write-Host ("Mediana ms/frame: {0:N1} ms (~{1:N2} FPS)" -f $medMs, $fpsEst)
    Write-Host ("Mediana draws   : {0:N0} draws/frame" -f $medDraws)
} else {
    Write-Host "No hay muestras con > 1000 draws/frame en este log."
}

# (b) Último bloque de timing de GPU (copystat.rs: "the card's time by command (timing run)" / "the card's time by what ran")
Write-Host "`n--- (b) Último bloque de timing GPU (SANGRIAVI_GPU_TIMING) ---" -ForegroundColor Yellow
$summaryMatches = Select-String -Path $Log -Pattern "the card's time by command \(timing run\), all "
if ($summaryMatches) {
    $lastSummary = $summaryMatches[-1]
    $startLine = $lastSummary.LineNumber
    $allLines = Get-Content $Log
    $endIdx = [Math]::Min($allLines.Count - 1, $startLine + 80)

    # Buscar también las líneas previas inmediatas de "the card's time by what ran"
    $whatRanStart = [Math]::Max(0, $startLine - 20)
    $whatRan = for ($i = $whatRanStart; $i -lt ($startLine - 1); $i++) {
        if ($allLines[$i] -match "the card's time by what ran:") {
            $allLines[$i]
        }
    }
    if ($whatRan) {
        Write-Host "[Por submission/trabajo]:"
        $whatRan | ForEach-Object { Write-Host $_ }
    }

    Write-Host "[Por comando (resumen y detalle)]:"
    for ($i = $startLine - 1; $i -le $endIdx; $i++) {
        $line = $allLines[$i]
        if ($line -match "the card's time by command \(timing run\)" -or $line -match 'heaviest') {
            Write-Host $line
        } elseif ($i -gt $startLine -and $line -notmatch "the card's time by command") {
            break
        }
    }
} else {
    $heaviest = Select-String -Path $Log -Pattern 'heaviest'
    if ($heaviest) {
        $heaviest | Select-Object -Last 60 | ForEach-Object { Write-Host $_.Line }
    } else {
        Write-Host "Sin datos de timing GPU en este log (hay que lanzar con -Timing / SANGRIAVI_GPU_TIMING=1)."
    }
}

# (c) Pipelines rechazados y errores device removed / 0x887A
Write-Host "`n--- (c) Pipelines rechazados y errores D3D12 ---" -ForegroundColor Yellow
$refused = @(Select-String -Path $Log -Pattern 'host pipeline refused')
Write-Host ("host pipeline refused : {0}" -f $refused.Count)

$devRemoved = @(Select-String -Path $Log -Pattern 'device removed|device_removed|0x887A')
Write-Host ("device removed/0x887A : {0}" -f $devRemoved.Count)
if ($devRemoved.Count -gt 0) {
    $devRemoved | Select-Object -Last 10 | ForEach-Object { Write-Host $_.Line }
}

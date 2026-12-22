<#
.SYNOPSIS
    Mide una lista de ajustes de SangriaVI uno por uno y deja una tabla de ms/frame.

.DESCRIPTION
    Para cada ajuste: arranca el juego con scripts\play-lowend.ps1 -Extra <ajuste>,
    espera a que cierres el juego, busca el log nuevo y saca la mediana con
    scripts\lowend-analyze.ps1.

    Juega el MISMO recorrido en cada vuelta (la mision del barco, 60 segundos).
    Cierra el juego con Alt+F4 cuando termine el tiempo.

.PARAMETER Segundos
    Aviso de tiempo por vuelta (solo informativo).

.PARAMETER Solo
    Nombres de ajustes a probar. Vacio: todos.

.PARAMETER DryRun
    No arranca el juego: solo imprime la configuracion de cada vuelta.

.EXAMPLE
    & .\scripts\probar-ajustes.ps1
.EXAMPLE
    & .\scripts\probar-ajustes.ps1 -Solo base,sin_recheck
#>
param(
    [int]$Segundos = 60,
    [string[]]$Solo = @(),
    [switch]$DryRun
)

Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force

$root = Split-Path $PSScriptRoot -Parent
$play = Join-Path $PSScriptRoot 'play-lowend.ps1'
$analyze = Join-Path $PSScriptRoot 'lowend-analyze.ps1'
$logs = Join-Path $env:LOCALAPPDATA 'SangriaVI\logs'
$csv = Join-Path $root 'ajustes-resultados.csv'

# Cada vuelta cambia UNA cosa respecto de la base.
$vueltas = @(
    @{ Nombre = 'base';                Ajuste = @{};                                        Nota = 'configuracion actual, sin cambios' },
    @{ Nombre = 'sin_recheck';         Ajuste = @{ SANGRIAVI_HEAP_RECHECK_EVERY = '0' };         Nota = 'no volver a mirar texturas ya subidas' },
    @{ Nombre = 'esperas_128';         Ajuste = @{ SANGRIAVI_LATE_WAIT_LISTS = '128' };          Nota = 'mas listas en el aire antes de esperar' },
    @{ Nombre = 'buffers_2';           Ajuste = @{ SANGRIAVI_MESH_BUFFERS = '2' };              Nota = 'anillo de malla de 2 buffers (32 MB mas de VRAM)' },
    @{ Nombre = 'buffer_512';          Ajuste = @{ SANGRIAVI_CARD_BUFFERS_MB = '512' };         Nota = 'copias del titulo en la tarjeta (gasta VRAM)' },
    @{ Nombre = 'combo_buffer_384';    Ajuste = @{ SANGRIAVI_CARD_BUFFERS_MB = '384' };         Nota = 'copias en la tarjeta con 384 MB: menos VRAM que 512' },
    @{ Nombre = 'land_6';              Ajuste = @{ SANGRIAVI_LAND_THREADS = '6' };              Nota = '6 hilos para el aterrizaje de copias' },
    @{ Nombre = 'output_540p';         Ajuste = @{ SANGRIAVI_OUTPUT_S = '960x540'; SANGRIAVI_SHARPEN = '0'; SANGRIAVI_COMPOSE_NAN = '0'; SANGRIAVI_D3D12_DRED = '0' }; Nota = 'salida 960x540, sin nitidez ni DRED' },
    @{ Nombre = 'indirect_2';          Ajuste = @{ SANGRIAVI_INDIRECT_BATCH = '2' };            Nota = 'anillo indirecto de 2 en vez de 4' },
    @{ Nombre = 'sin_sombras';         Ajuste = @{ SANGRIAVI_SKIP_SHADOW_PASSES = '1' };        Nota = 'sin pases de sombra: mira si aparecen huecos' },
    @{ Nombre = 'sin_guardias_shader'; Ajuste = @{ SANGRIAVI_LDS_BOUNDS = '0'; SANGRIAVI_NAN_SCRUB = '0' }; Nota = 'AVISO: cambia la clave de la cache, la primera vuelta retraduce shaders' },
    @{ Nombre = 'shaders_20ms';        Ajuste = @{}; Saltar = '8f9eb68d0c6dd5cf,542cf11d9113c8ad,15830160012e9dc8,776d835da5ffa646'; Nota = 'los 4 compute de unos 20 ms juntos' }
)

if ($Solo.Count -gt 0) {
    $vueltas = $vueltas | Where-Object { $Solo -contains $_.Nombre }
}

$resultados = @()

foreach ($v in $vueltas) {
    Write-Host ''
    Write-Host "===== $($v.Nombre): $($v.Nota) =====" -ForegroundColor Cyan

    $antes = (Get-ChildItem $logs -Filter 'play-*.log' -ErrorAction SilentlyContinue |
              Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName

    if ($v.Saltar) {
        $opts = @{ Skip = $v.Saltar }
    } else {
        $opts = @{ Extra = $v.Ajuste }
    }

    if ($DryRun) {
        & $play @opts -DryRun
        continue
    }

    Write-Host "Juega unos $Segundos segundos y cierra el juego (Alt+F4)." -ForegroundColor Yellow
    $t0 = Get-Date
    & $play @opts

    Start-Sleep -Seconds 3
    $nuevo = Get-ChildItem $logs -Filter 'play-*.log' |
             Where-Object { $_.LastWriteTime -ge $t0 -and $_.FullName -ne $antes } |
             Sort-Object LastWriteTime -Descending | Select-Object -First 1

    if (-not $nuevo) {
        Write-Host 'Sin log nuevo: vuelta descartada.' -ForegroundColor Red
        continue
    }

    # El analisis escribe con Write-Host (flujo 6). Con "2>&1" el texto no se
    # capturaba y la fila salia con Ms y Draws vacios.
    $texto = & $analyze -Log $nuevo.FullName *>&1 | Out-String
    # Acepta coma o punto decimal: la salida del analisis puede venir como "272,1 ms".
    $m = [regex]::Match($texto, 'Mediana ms/frame:\s*([0-9]+(?:[.,][0-9]+)?)')
    $d = [regex]::Match($texto, 'Mediana draws\s*:\s*([0-9]+(?:[.,][0-9]+)?)')
    $ms = if ($m.Success) {
        [double]::Parse(($m.Groups[1].Value -replace ',', '.'), [Globalization.CultureInfo]::InvariantCulture)
    } else { $null }
    $fps = if ($ms) { [math]::Round(1000 / $ms, 2) } else { $null }

    $resultados += [pscustomobject]@{
        Ajuste = $v.Nombre
        Ms     = $ms
        Fps    = $fps
        Draws  = if ($d.Success) { $d.Groups[1].Value -replace ',', '.' } else { '' }
        Log    = $nuevo.Name
    }
    if ($null -eq $ms) {
        Write-Host '  -> sin mediana en el log: fila vacia.' -ForegroundColor Yellow
    } else {
        Write-Host ("  -> {0} ms  ({1} FPS)" -f $ms, $fps) -ForegroundColor Green
    }
}

if ($resultados.Count -gt 0) {
    $resultados | Export-Csv $csv -NoTypeInformation -Encoding UTF8
    Write-Host ''
    $resultados | Sort-Object Ms | Format-Table -AutoSize
    Write-Host "Tabla guardada en $csv"
}

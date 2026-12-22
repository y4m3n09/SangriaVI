<#
.SYNOPSIS
    Lanzador Max-FPS y Anti-Freeze de SangriaVI 1.x (SangriaVI) para GTX 750 Ti 2 GB + i7-6700K.
#>
param(
    [switch]$DryRun,
    [hashtable]$Extra = @{}
)

Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force

if (-not $DryRun) {
    Get-Job | Stop-Job -PassThru -ErrorAction SilentlyContinue | Remove-Job -Force -ErrorAction SilentlyContinue
    Get-Process sangriavi, sangriavi_sm -ErrorAction SilentlyContinue | Stop-Process -Force
}

$env:SANGRIAVI_DATA_DIR = "$env:LOCALAPPDATA\SangriaVI\data"
$env:SANGRIAVI_CACHE_DIR = "$env:LOCALAPPDATA\SangriaVI\cache-nvidia-2"
Remove-Item Env:SANGRIAVI_SKIP_RT_RESOLVE, Env:SANGRIAVI_WATER_TRANSMISSION, Env:SANGRIAVI_HAIR_SHADOW_MASKS, Env:SANGRIAVI_PIPELINE_PANIC_CATCH -ErrorAction SilentlyContinue

# Inyectar ajustes Ultra-Potato en settings.xml
$xmlPath = Join-Path $env:SANGRIAVI_DATA_DIR '7952987A\storage\settings\settings.xml'
if (-not $DryRun -and (Test-Path $xmlPath)) {
    if (-not (Test-Path "$xmlPath.original")) { Copy-Item $xmlPath "$xmlPath.original" -Force }
    $xmlText = [IO.File]::ReadAllText($xmlPath)
    $potato = [ordered]@{
        rtDynamicShadows                    = 'false'
        rtLODLightShadows                   = 'false'
        ssroSampleCount                     = '0'
        motionBlur                          = 'false'
        shadowParticleShadows               = 'false'
        sharpenEnabled                      = 'false'
        waterReflectionSSR                  = 'false'
        waterReflectionResX                 = '128'
        waterReflectionResY                 = '64'
        damageModelsEnabled                 = 'false'
        grassLod                            = '0.000000'
        lodScale                            = '0.150000'
        smallCullThreshold                  = '4.000000'
        texLodScale_Global                  = '1.500000'
        manualMipBias                       = '0.500000'
        decorationResolutionShift           = '3'
        anisotropicFiltering                = '4'
        directionalScreenSpaceShadowQuality = '0.000000'
        worldHeightShadowQuality            = '0.000000'
        gamma                               = '65'
        vSync                               = '0'
    }
    foreach ($k in $potato.Keys) {
        $xmlText = [regex]::Replace($xmlText, "(<$k value=`")[^`"]*(`" />)", "`${1}$($potato[$k])`${2}")
    }
    $xmlText = [regex]::Replace($xmlText, '(<uiResolution>\s*<width value=")[^"]*(" />\s*<height value=")[^"]*(" />)', '${1}1280${2}720${3}')
    [IO.File]::WriteAllText($xmlPath, $xmlText, (New-Object Text.UTF8Encoding $false))
    Write-Host "Ultra-Potato settings.xml aplicado (valores probados de play-lowend)." -ForegroundColor Green
}

$skipList = @('51e19585b4753814','aaabcd7a8ec90db8','9f3ecb8d133084bf','2a00e6082220d9a5','cb90a66c7fe122aa','a64f464c720ebaed','8bbcbda6008eaa37')

$more = @{
    SANGRIAVI_PANEL               = '1'
    SANGRIAVI_PROMPTS             = 'pc'
    SANGRIAVI_MENU                = '1'
    SANGRIAVI_NO_BARYCENTRICS     = '1'
    SANGRIAVI_MAX_MESH_DRAWS      = '0'
    SANGRIAVI_OUTPUT_S            = '1280x720'
    SANGRIAVI_RENDER_SCALE        = '0.3333'
    SANGRIAVI_OWN_UPSCALER        = '1'
    SANGRIAVI_SIM_MAX_STEP_MS     = '125'
    SANGRIAVI_TEXTURE_BUDGET_MB   = '256'
    SANGRIAVI_CARD_BUFFERS_MB     = '256'
    SANGRIAVI_WINDOW_KB           = '256'
    SANGRIAVI_WINDOW_TAILS        = '1'
    SANGRIAVI_RT_RESOLVE          = '0'
    SANGRIAVI_ACTIVATE_RAYS       = '0'
    SANGRIAVI_SKIP_RT_SHADOW      = '1'
    SANGRIAVI_AMBIENT             = '0.8'
    SANGRIAVI_AMBIENT_FLOOR       = '1.2'
    SANGRIAVI_AMBIENT_SHADE       = '0.15,0.3'
    SANGRIAVI_AMBIENT_NEAR        = '1'
    SANGRIAVI_AMBIENT_MOST        = '1'
    SANGRIAVI_SHADER_OPT          = '511'
    SANGRIAVI_SKIP_PIPELINES      = ($skipList -join ',')
    SANGRIAVI_BATCH_WAIT_SOURCES  = '1'
    SANGRIAVI_BARRIER_MERGE       = '1'
    SANGRIAVI_SHARPEN             = '0.85'
    SANGRIAVI_MESH_BUFFERS        = '1'
    SANGRIAVI_FAST_CLAMP          = '1'
    SANGRIAVI_BATCH_RING          = '4'
    SANGRIAVI_LAND_THREADS        = '4'
    SANGRIAVI_LAND_SKIP           = '1'
    SANGRIAVI_WIDE_MERGE          = '1'
    SANGRIAVI_SKIP_INDIRECT_CLAMP = '0'
    SANGRIAVI_BATCH_NO_WAIT       = '1'
    SANGRIAVI_WC_NO_BACK_ANY      = '1'
    SANGRIAVI_PIPELINE_WAIT_MS    = '0'
    SANGRIAVI_THIN_THREADS        = '4'
    SANGRIAVI_VIEW_THREADS        = '4'
    SANGRIAVI_MAP_THREADS         = '2'
    SANGRIAVI_REMAP_BOOST         = '0'
    SANGRIAVI_REMAP_SPANS         = '1'
    SANGRIAVI_UNGUARD_RUNS        = '1'
    SANGRIAVI_QUICK_FIND          = '1'
    SANGRIAVI_HEAP_RECHECK_EVERY  = '8192'
    SANGRIAVI_PIPELINE_PANIC_CATCH = '1'
}

foreach ($k in $Extra.Keys) { $more[$k] = "$($Extra[$k])" }

if (-not $DryRun) {
    # Anti-Freeze: 6 hilos (0x3F) + BelowNormal para dejar 2 hilos libres a Windows/Audio/Afterburner
    Start-Job -ScriptBlock {
        for ($i = 0; $i -lt 1800; $i++) {
            Start-Sleep -Seconds 2
            $procs = Get-Process sangriavi, sangriavi_sm -ErrorAction SilentlyContinue
            foreach ($p in $procs) {
                try {
                    $p.PriorityClass = 'BelowNormal'
                    $p.ProcessorAffinity = [IntPtr]0x3F
                } catch {}
            }
        }
    } | Out-Null
}

$playScript = Join-Path $PSScriptRoot 'play-nvidia.ps1'
& $playScript `
    -Exe "D:\GTA6_CYBERLEEK\GTA6.Xbox.v1.0.2.1-CYBERLEEK\game_scarlett_master.exe" `
    -Build 'diag' `
    -NoDlss `
    -NoSmoothMotion `
    -NoFrameGen `
    -NoPrecompile `
    -WindowsBarMB 0 `
    -Log `
    -DryRun:$DryRun `
    -More $more

# Starts the title with the settings this fork is played with (README.md, "How to run it").
#   scripts\play.ps1 -Exe <path of your own copy's executable>
# -Safe         without the newer, faster ways (the first thing to try when something is wrong)
# -RayTracing   the title's own ray-traced indirect light: lit interiors, about a third slower
# -Build        target\diag (the default, the build all measurements are of) or target\release
# -More         other settings: -More @{SANGRIAVI_PANEL='1'}
# Run it from a normal window, not as administrator: the driver then keeps its shader cache elsewhere.
param(
    [Parameter(Mandatory)][string]$Exe,
    [switch]$Safe,
    [switch]$RayTracing,
    [ValidateSet('diag', 'release')][string]$Build = 'diag',
    [hashtable]$More = @{}
)
$settings = @{
    SANGRIAVI_TEXTURE_NO_WAIT = '1'; SANGRIAVI_RELAY = '2'; SANGRIAVI_WIDE_BACK = '1'; SANGRIAVI_CARD_REHASH_RUNS = '1'
    SANGRIAVI_JOIN_COPIES = '1'; SANGRIAVI_INDIRECT_WINDOW = '1'; SANGRIAVI_RELAY_COPY = '1'; SANGRIAVI_CARD_STEPS = '2'
    SANGRIAVI_INDIRECT_BATCH = '2'; SANGRIAVI_MAP_THREADS = '1'; SANGRIAVI_TITLE_PRIORITIES = '0'; SANGRIAVI_CARD_AWAKE = '1'
    SANGRIAVI_SHOW_AFTER = '1'; SANGRIAVI_AMBIENT = '0.8'; SANGRIAVI_D3D12_DRED = 'light'; SANGRIAVI_SKIP_PIPELINES = 'none'
}
if ($Safe) {
    $settings.SANGRIAVI_UNDER_WIDE = '0'; $settings.SANGRIAVI_LAND_ECHO = '0'
} else {
    $settings.SANGRIAVI_THIN = '1'; $settings.SANGRIAVI_JOIN_PARTS = '8'; $settings.SANGRIAVI_UPLOAD_AHEAD = '1'
}
if ($RayTracing) { $settings.SANGRIAVI_BVH_BUILDER = '1' }
foreach ($k in $More.Keys) { $settings[$k] = $More[$k] }

$sangriavi = Join-Path $PSScriptRoot "..\target\$Build\sangriavi.exe"
if (-not (Test-Path $sangriavi)) { Write-Host "No $sangriavi. Build it first (README.md)."; return }
if (-not (Test-Path $Exe)) { Write-Host "No $Exe."; return }
# (Other settings left over in this window go; where your files are stays.)
$paths = 'SANGRIAVI_CONFIG', 'SANGRIAVI_GAME_DIR', 'SANGRIAVI_CACHE_DIR', 'SANGRIAVI_DATA_DIR'
Get-ChildItem Env:SANGRIAVI_* | Where-Object { $_.Name -notin $paths } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
foreach ($k in $settings.Keys) { Set-Item "Env:$k" $settings[$k] }
$Exe = (Resolve-Path $Exe).Path
Push-Location (Join-Path $PSScriptRoot '..')   # sangriavi.toml is looked for here
try { & $sangriavi run $Exe --execute } finally { Pop-Location }

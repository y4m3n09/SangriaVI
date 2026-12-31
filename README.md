# SangriaVI v6.8.8

**SangriaVI** is an open-source, high-performance Windows (DirectX 12) compatibility layer for running the Xbox Series build (`1.0.2.1`) natively on PC — engineered from the ground up for **100% shader coverage**, **ultra-low VRAM hardware (from 2 GB Feature Level `11_0` GPUs up to modern RTX/RDNA)**, **HUD-less Motion-Vector Frame Generation on any D3D12 GPU**, **native OptiSIX + RAGE 9 `0x6F8` Engine Graphical Tweaks**, **full F4 Mod Menu with streaming Vehicle Spawner**, and **stutter-free Pro Audio**.

---

## v6.8.8 (Windows 10 Crash Fix: Bundled `Get-D3D12.cmd` + Agility SDK Auto-Detection)

- **Bundled `Get-D3D12.cmd` + `scripts\get-d3d12.ps1` Directly in the Release ZIP**:
  - Windows 10's built-in Direct3D 12 stops at Shader Model `6.5` (translated shaders require `6.6`), causing all pipelines to be refused and a `0xc0000005` crash without `D3D12\D3D12Core.dll`.
  - Release ZIPs now include `Get-D3D12.cmd` and `scripts\get-d3d12.ps1` right beside `sangriavi.exe`.
- **Smart Target Folder (`scripts/get-d3d12.ps1`)**:
  - Automatically installs `D3D12\D3D12Core.dll` beside `sangriavi.exe` in flat release folders (keeps `target\diag\D3D12` for dev builds).
- **Fixed Engine Warning Path (`apps/sangriavi/src/agility.rs`)**:
  - Corrected the misleading `d3d12\Get-D3D12.cmd` message to `Get-D3D12.cmd beside sangriavi.exe`.
- **Launcher Windows 10 Check (`launcher/SangriaVILauncher.cs`, C# 5)**:
  - *PC Setup* now detects Windows 10 (`CurrentBuildNumber < 22000`) and clearly flags `D3D12\D3D12Core.dll` as `MISSING` / `FALTA` with instructions to run `Get-D3D12.cmd` once (shows `OPTIONAL` on Windows 11).
- Includes all `v6.8.7` UX fixes, `v6.8.6` performance gains (`7.30 FPS_MED` native / `14–16 FPS` FG 2X UNI on GTX 750 Ti 2 GB), `v6.8.5`, `v6.8.4`, `v6.8.3`, `v6.8.2`, `v6.8.1`, `v6.8.0`, and `v6.7.3`.

---

## v6.8.7 (Launcher UX Fixes: Clear Shader Warm Completion Banner + Optional Prompt Glyph Badges)

- **Clear Shader Compiler (`warm`) Completion Banner (`launcher/SangriaVILauncher.cs`)**:
  - Added a clear green banner in Spanish/English when `sangriavi warm` completes successfully (`=== DONE! SHADERS COMPILED - YOU CAN CLOSE THIS WINDOW AND CLICK PLAY ===`), preventing users from thinking the PowerShell window hung when it returns to `PS>`. On error, prints a yellow hint reminding users to click *Play* once first if `0` shaders were found.
- **PC Setup Clarity (`launcher/SangriaVILauncher.cs`)**:
  - Changed missing `pc_prompt_glyphs.gfx`, `ps_prompt_glyphs.gfx`, `ps_live_prompt_glyphs.gfx`, and `prompt_glyph_movies.py` badges from `MISSING` / `FALTA` to **`OPTIONAL` / `OPCIONAL`**, keeping `MISSING` strictly for required binaries (`sangriavi.exe` and Direct3D 12 Runtime).
- **Launcher `--full-test`**: `PASS=43 FAIL=0` (C# 5).
- Includes all `v6.8.6` performance gains (`7.30 FPS_MED` native / `14–16 FPS` FG 2X UNI on GTX 750 Ti 2 GB via ropes & secondary particles skip), `v6.8.5` (`-11 ms` RT/BVH velocity skip + Drive-Off FG toggle), `v6.8.4`, `v6.8.3`, `v6.8.2`, `v6.8.1`, `v6.8.0`, and `v6.7.3`.

---

## v6.8.6 (`+7%` Native FPS Record on 2 GB GPUs: Ropes & Secondary Particles Shader Skip)

- **Ropes & Secondary Particles Shader Skip (`SANGRIAVI_SKIP_SHADER_NAMES`)**:
  - Added 7 verified non-essential rope/particle shaders (`VS_RopeTransformD`, `PS_DeferredTextured_7def2133`, `ptfx_VS_aba1527f`, `ptfx_PS_nolocallights_aba1527f`, `ptfx_CS_PreRenderSprite`, `CS_UpdateParticles`, `CS_DrawBatch`) to the RT-OFF low-VRAM skip list in `launcher/SangriaVILauncher.cs`.
  - Live-verified on GTX 750 Ti 2 GB (`0.3333x`, `VIEW_DIST=5`, `AMBIENT_RATE=4`, `Fast Math=1`): **`FPS_MED` `6.70–6.90 → 7.30` native (`7.96` avg / `16.20` max = `14–16 FPS` FG 2X UNI)**, **`FRAME_MED` `145.5–151.0 ms → 137.3 ms` (`-8` to `-13 ms`)**, **`PREP_MED` `26.3 ms`**, **`GPU_MED` `66.2 ms`**, **`COPYBACK_MED` `13.9 ms`**, **`1% min 7 fps` flat**, `VRAM 1.77–1.79 GB`, `Drops 0`, `0` errors, clean `_3.png`/`_4.png` captures.
- **Launcher `--full-test`**: `PASS=43 FAIL=0` (C# 5).
- Includes all `v6.8.5` gains (`-11 ms` RT/BVH velocity shader family skip, opt-in Drive-Off FG toggle, opt-in `SANGRIAVI_EXTRA_TWEAKS`), `v6.8.4` (Anti-Spike 2X Motion pacer, F4 Mod Menu fixes), `v6.8.3`, `v6.8.2`, `v6.8.1`, `v6.8.0`, and `v6.7.3`.

---

## v6.8.5 (`-11 ms` / `-14%` GPU Time via RT/BVH Velocity Shader Family Skip + Opt-In Drive-Off Frame Gen Toggle)

- **`-11 ms` (`-14%`) GPU Time via RT/BVH Velocity Shader Family Skip (`SANGRIAVI_SKIP_SHADER_NAMES`)**:
  - Extended the verified `CSComputeSkinningRigidVelocity` skip to the full RT/BVH skinning velocity family (`CSComputeSkinningDefaultVelocity`, `CSComputeSkinningPedVelocity`, `CSComputeSkinningPedBlendShapesSecMotionVelocity`, `CSComputeSkinningDeformableRigidVelocity`), which is dead work when Ray Tracing is OFF.
  - Live-verified across 2 passes on GTX 750 Ti 2 GB (`0.3333x`, `VIEW_DIST=5`, `AMBIENT_RATE=4`, `Fast Math=1`): **`GPU_MED` `78.5 ms → 66.2–69.0 ms` (`-11 ms`)**, **`FPS_MED` `6.50 → 6.70–6.90` native (`14–15 FPS` FG 2X UNI)**, **`FRAME_MED` `154.4 → 145.5–151.0 ms`**, **`1% min` `4–5 fps → 7 fps`**, `VRAM 1.77 GB`, `Drops 0`, `0` errors, clean `_3.png`/`_4.png` captures.
- **Opt-In Drive-Off Frame Gen (`SANGRIAVI_SOFT_FG_DRIVE_OFF=1`, Default OFF)**:
  - Mirrors `PLAYER_DRIVING` from `sangriavi-hle` (`kbm.rs`) into `sangriavi-gpu` (`soft_fg.rs`, `host.rs`) so players who want lower steering input latency while driving can automatically bypass 2X Motion interpolation in vehicles and re-enable it on foot.
  - Exposed as **"Soltar FG al conducir"** / **"Drop FG while driving"** in `launcher/SangriaVILauncher.cs` (`--full-test` `PASS=43 FAIL=0`).
- **Opt-In Experimental `0x6F8` Tweaks (`SANGRIAVI_EXTRA_TWEAKS`, Default OFF)**:
  - Added optional Darner-verified `0x6F8` RAGE 9 knobs (`mb,decor,texdist,cull,lens,time`, GPL-3.0 credited) in `crates/sangriavi-loader/src/engine_tweaks.rs` behind `SANGRIAVI_EXTRA_TWEAKS` (kept default OFF as they were neutral on 2 GB GPUs).
- Includes all `v6.8.4` fixes (Anti-Spike 2X Motion pacer, F4 Mod Menu vehicle/weapons fixes, calibrated 4 launcher profiles), `v6.8.3` (`SANGRIAVI_CULL_ADAPTIVE` + WDDM Residency Priority default-OFF), `v6.8.2` (`SANGRIAVI_CULL_SUBRANGE` + `DispatchMesh` crash guard), `v6.8.1`, `v6.8.0`, and `v6.7.3`.

---

## v6.8.4 (Anti-Spike 2X Motion Pacer + `+4.7%` Native FPS BVH Skinning Skip + F4 Mod Menu Vehicle/Weapons Fixes)

- **Anti-Spike Universal FL `11_0` 2X Motion Pacer (`crates/sangriavi-gpu/src/soft_fg.rs`)**:
  - Replaced the single-EMA interval estimator with a **3-frame median window** (`recent_dt[3]`) + spike-clamped target (`ema.min(med_dt * 1.08)`) at `0.47 * target_dt`, preventing occasional frametime spikes from causing judder on subsequent frames.
  - Live-verified on GTX 750 Ti 2 GB (`0.3333x`, `VIEW_DIST=5`, `AMBIENT_RATE=4`, `Fast Math=1`): flat frametime graph (**`149.0 ms` avg vs `151 ms` worst / `1% min 7 fps`**), **`FPS_MED=6.60` / `FPS_MAX=7.50` native (`13–15 FPS` FG 2X UNI)**, `FRAME_MED=153.1 ms`, `PREP_MED=34.6 ms`, `COPYBACK_MED=15.4 ms`, `VRAM=1.84 GB`, `Drops 0`, `0` errors, clean `_3.png`/`_4.png` captures.
- **`+4.7%` Native FPS via `CSComputeSkinningRigidVelocity` Skip (`8f9eb68d0c6dd5cf`)**:
  - Added `8f9eb68d0c6dd5cf` (RT/BVH rigid velocity skinning, unused when RT is OFF) to `SANGRIAVI_SKIP_PIPELINES` in the launcher (`-3` to `-7 ms` GPU, `6.40 → 6.70 FPS` native, `0` visual artifacts).
- **F4 Mod Menu Fixes (`apps/sangriavi/src/game_actions.rs`)**:
  - Added `me[0] != 0` player reference guards to all vehicle actions (`repair`, `clean`, `flip`, `god`, `boost`) and periodic 60-frame persistence for **Vehicle Indestructible**, **Infinite Ammo** (also syncing `SET_PED_INFINITE_AMMO_CLIP`), and **No Reload** so they stay active when switching vehicles or weapons.
- **Calibrated All 4 Launcher Profiles (`launcher/SangriaVILauncher.cs`, `--full-test` `PASS=43 FAIL=0`)**:
  - **Ultra 2 GB**, **FPS máximos (2 GB, GI 1/4)**, **Rendimiento (4–8 GB)**, and **Equilibrado (12 GB+)** tuned with verified `2x Motion` / native settings and zero shader cache invalidation.

---

## v6.8.3 (`+15%` to `+33%` Native FPS: Adaptive 64 KiB `CULL_ZONES` + WDDM Residency Priority Default-OFF)

- **`SANGRIAVI_CULL_ADAPTIVE` Default-ON (`-87%` CPU Snapshot Bytes, `COPYBACK` Cut in Half)**:
  - Added a lock-free 384-bit (`[AtomicU64; 6]`) active 64 KiB block tracker over the 3 `CULL_ZONES` (`22 MiB`) in `crates/sangriavi-gpu/src/draw.rs` and `crates/sangriavi-gpu/src/shadow.rs`. Probes all 3 bands on startup (frames `< 16`) and every 32nd frame; on the other 31/32 frames it only declares active 64 KiB blocks (`±1` neighbor margin). Opt out with `SANGRIAVI_CULL_ADAPTIVE=0`.
  - Cuts CPU snapshotted MB/frame from **`56.2 MB` (`12.4 ms`) → `6.1–8.5 MB` (`1.6–1.8 ms`)** and `COPYBACK_MED` from **`27.5–32.2 ms` → `11.1–14.4 ms`** (`0` visual artifacts, `Drops 0`).
- **`SANGRIAVI_RESIDENCY_PRIORITY` Default-OFF (`VRAM 2.01 → 1.93 GB`, Cleaner WDDM Paging on 2 GB GPUs)**:
  - Lowered/custom WDDM residency priorities could cause Windows to evict hot active textures over PCIe on overfull 2 GB GPUs while pinning cold targets (inspired by Shiraz's 4 GB finding). Now defaults to **OFF** (Windows default priorities; opt in with `SANGRIAVI_RESIDENCY_PRIORITY=1`).
- **Combined Live 3D Verification on GTX 750 Ti 2 GB (`Ultra 2 GB` `0.5x`, `Fast Math=1`, `0` Errors/Panics/Artifacts, `Drops 0`)**:
  - **`FPS_MED`**: `5.0–5.1` (`v6.8.2`) → **`5.80–6.70`** (`FPS_MAX=6.80`, **`+15%` to `+33%` native FPS** = **`11–15 FPS` FG 2X UNI**, `1% min 6 fps`).
  - **`GPU_MED`**: `77.5–98.4 ms` → **`68.9–91.6 ms`** (`70.5 ms` @ 1389 draws) | **`PREP_MED`**: `41.2 ms` | **`COPYBACK_MED`**: `11.1–14.4 ms` | **`VRAM`**: **`1.93 / 1.69 GB`**.
  - Zero shader translation key changes (existing `Fast Math` cache `521fe754cfcd7b0f` remains 100% valid).
- Includes all `v6.8.2` fixes (`SANGRIAVI_CULL_SUBRANGE` default-ON, `DispatchMesh` `!mesh_as_compute()` crash guard), `v6.8.1` (`SANGRIAVI_WC_NO_BACK_MIN_KB=256`), `v6.8.0` RAGE 9 `0x6F8` Engine Graphical Tweaks, Darner `light.rs` RT-off skips, 4 GB / 8 GB VRAM profile fixes, and `v6.7.3` AMD Radeon Wave64 fix.
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.8.2 (`SANGRIAVI_CULL_SUBRANGE` Default-ON `-78 ms` CPU/frame + DispatchMesh Crash Fix on GPUs without Mesh Shaders)

- **`SANGRIAVI_CULL_SUBRANGE` Now Default-ON (`-78.2 ms` CPU/frame, `PREP -49.5%` / `COPYBACK -54.5%`)**:
  - The 7 `CS_*_BatchCull*` shaders declared their **whole 174 MiB output heap** for the copy-back while only writing **~23–46 KB per frame**, forcing a full-range comparison every frame.
  - The declared *write* range is now narrowed to the 3 real write bands (`CULL_ZONES`, cached per pipeline); the refresh (read) side stays whole. Compared range drops from **174 MiB to ~19 MiB (9× less)**.
  - Live-verified on GTX 750 Ti 2 GB (`Ultra 2 GB` `0.5x`, Jason's porch): `PREP` **`80.2 → 40.5 ms`**, `COPYBACK` **`70.7 → 32.2 ms`**, `FPS_MED` **`4.70 → 5.10`** (avg `5.44`), `Drops 0`, clean `_3.png`/`_4.png` captures.
- **Fixed `0x80004005` Crash ("a host command list did not close") After `DispatchMesh`**:
  - On hosts **without Mesh Shaders** (GTX 750 Ti / FL `11_0`, mesh programs run as compute), the direct `DispatchMesh` path could record the command with a non-mesh PSO when the compute fallback was not ready yet (shared `SANGRIAVI_PIPELINE_WAIT_MS` budget exhausted between the two pipeline lookups) — the command list then failed to close.
  - `crates/sangriavi-gpu/src/draw.rs` now requires `!mesh_as_compute()` before recording `DispatchMesh`; on such hosts the draw is dropped instead of crashing. Verified: 0 `did not close`, 0 `DispatchMesh` warnings over a full run.
- Includes all `v6.8.1` gains (`-30.2 ms` `PREP + COPYBACK` via `SANGRIAVI_WC_NO_BACK_MIN_KB=256`), `v6.8.0` RAGE 9 `0x6F8` Engine Graphical Tweaks (`-26.5%` GPU time), Darner `light.rs` RT-off shader skips, 4 GB / 8 GB VRAM profile fixes, and `v6.7.3` AMD Radeon Wave64 fix.
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.8.1 (`-30 ms` CPU `PREP + COPYBACK` Reduction via `SANGRIAVI_WC_NO_BACK_MIN_KB=256`)

- **Cut `-30.2 ms/frame` of Wasted CPU Snapshot & Copyback Diffing (`SANGRIAVI_WC_NO_BACK_MIN_KB=256`)**:
  - Previously, `SANGRIAVI_WC_NO_BACK_MIN_KB` defaulted to `1024 KB`, causing every `256–999 KB` write-combined shared buffer (`640 KB`, etc.) to be snapshotted and byte-diffed every frame even when finding `0` changed bytes.
  - Lowering the threshold to `256 KB` cuts `COPYBACK` by **`-22.8 ms`** (`84.6 → 61.8 ms`) and `PREP` by **`-7.4 ms`** (`89.2 → 81.8 ms`), lifting average FPS by **`+8.5%`** (`4.22 → 4.58` avg / `5.50` max native = **`11 FPS` FG 2X**, `177.4 ms/frame`, `1% min 5 fps` flat, `Drops 0`, zero artifacts) on GTX 750 Ti 2 GB.
- Includes all `v6.8.0` RAGE 9 `0x6F8` Engine Graphical Tweaks (`-26.5%` GPU time), Darner `light.rs` RT-off shader skips, 4 GB / 8 GB VRAM profile fixes, and `v6.7.3` AMD Radeon Wave64 fix.
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.8.0 (In-Memory RAGE 9 `0x6F8` Engine Graphical Tweaks `-26.5%` GPU Time + 4 GB / 8 GB VRAM Profile Fixes)

- **In-Memory RAGE 9 `0x6F8` Engine Graphical Tweaks (`crates/sangriavi-loader/src/engine_tweaks.rs`, GPL-3.0-or-later — credited to [TrustNo1/Darner](https://git.gtahub.st/TrustNo1/Darner) & Hustler)**:
  - Hooks `frame_settings_mgr_apply` (`0x1D7_0C40`) directly in memory to lower 35+ (`low`, 4–8 GB) to 53+ (`ultra_low`, 2 GB) hidden RAGE 9 graphics, volumetric raymarch, lighting, GI, reflection, hair simulation/GPU budget, water sim, POM, and streaming settings **before the engine schedules passes** — keeping SSS and water SSR intact so skin and water never turn black.
  - Combined with Darner's verified RT-off `light.rs` shader skips (`CS_DefragHeap`, shimmering air, glass resolve, distant RT shadows, water light), cuts **pure GPU time by `-26.5%` (`97.4 ms → 71.6 ms`)** on GTX 750 Ti 2 GB in open world (`Ultra 2 GB` `0.5x` crisp: **`10–11 FPS` FG 2X**, `VRAM 2.03–2.04 GB`, `CPU 63 ms`, `Drops 0`, zero artifacts).
- **4 GB Laptop & 6–8 GB+ VRAM Profile Fixes**:
  - **4 GB GPUs** (RTX 3050 Ti / GTX 1650 4 GB): lowered `CARD_ROOM_FOR_TARGETS_MB` to `512 MB`, `bufMB` to `128 MB`, enabled `SANGRIAVI_MIP_SKIP_MIN=1024` (`-620 MB` VRAM) + `SANGRIAVI_ENGINE_TWEAKS=low` to eliminate VRAM-spike crashes on 4 GB laptops.
  - **6–8 GB & 12 GB+ GPUs**: raised texture budgets to **`3072 MB`** (6–8 GB) and **`4096 MB`** (12 GB+) so mid/high-VRAM GPUs don't throttle or swap textures unnecessarily.
- Includes `v6.7.3` AMD Radeon Wave64 fix, `v6.7.2` GPU-profiled compute skips + selective BC1–BC7 mip skip, 1-click DX12 VRAM Liberation & `TdrDelay 30s`, and full F4 Mod Menu (`9/9` vehicles).
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.7.3 (AMD RX 580 / Radeon Wave64 Black-World Hotfix)

- **Fixed Black World (HUD-Only) on AMD Radeon GPUs (RX 580 / Polaris / RDNA)**:
  - Properly detects `GpuVendor = "AMD"` / `"Intel"` in the WMI fallback (`DetectHardware`).
  - **Preparar Shaders (`warm`) now uses `SANGRIAVI_HOST_MAX_WAVE=64` on AMD GPUs** instead of hardcoded `32`, so the warmed shader/pipeline cache matches AMD's native Wave64 runtime key.
  - **Disabled NVIDIA-only `SANGRIAVI_PAIRED_FOR` Wave32 paired-lane overrides on AMD GPUs**, preventing black-world / broken lighting on native Wave64 cards.
- Includes all `v6.7.2` gains (`+21.4%` clean FPS from GPU-profiled shader skips + `-400` to `-750 MB` VRAM selective BC1–BC7 mip skip + 4 GB laptop TDR fixes).
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.7.2 (+21.4% Clean FPS from GPU-Profiled Shader Skips + Selective BC1–BC7 Mip Skip `-620 MB` VRAM)

- **GPU-Profiled Deadweight Compute Skips (`SANGRIAVI_SKIP_SHADER_NAMES`, `+21.4%` Real FPS, 0 Visual Artifacts)**:
  - Profiled every GPU command on GTX 750 Ti (`SANGRIAVI_GPU_TIMING=1`) and live-bisected in 3D with screenshot verification.
  - Added 3 100%-artifact-free compute skips (`CS_GatherRaymarchedLocalLightsClassified`, `CS_DOF2TileClassificationDownsample8x8`, `CS_ComputeLensParameters`) to Fast Shader + RT OFF profiles (`Ultra 2 GB`, `FPS máximos 2 GB`, `Rendimiento 4–8 GB`), cutting frame time by **`-37 ms/frame`** (`4.20 → 5.10` med / `6.50` max native = **`10.2–13.0 FPS` FG 2X** in `Ultra 2 GB` `0.5x` crisp).
- **Selective BC1–BC7 World Texture Mip Skip (`SANGRIAVI_MIP_SKIP_MIN`, `-400` to `-750 MB` VRAM, 0 Black Faces/Walls)**:
  - New `SANGRIAVI_MIP_SKIP_MIN` guard in `crates/sangriavi-gpu/src/resource.rs`: when `>= 1024`, restricts top-mip skipping **strictly to BC1–BC7 compressed world textures (`DXGI 70..=84 | 94..=99`) with `>= 8` mip levels**, leaving all uncompressed textures, UI, and character/face uploads 100% untouched.
  - Automatically enabled on low-VRAM setups (`MIN=1024` on `<= 2.5 GB` GPUs → drops open-world VRAM from `2.66 GB` to **`1.91–2.04 GB`**; `MIN=2048` on `<= 4.5 GB` laptops → saves `-400 MB` VRAM and helps eliminate `DXGI_ERROR_DEVICE_HUNG` load-screen TDR crashes on GTX 1650 / RTX 3050 4 GB).
- **Live 3D Verified on GTX 750 Ti 2 GB**:
  - `Ultra 2 GB (0.5x crisp, 150 m, Trees ON)`: `10–13 FPS` FG 2X, `VRAM 2.04 GB`, `Drops 0`, zero artifacts.
  - `FPS máximos 2 GB (0.3333x, Extreme, 100 m)`: **`11–12.2 FPS` FG 2X**, **`GPU 42.5 ms`**, **`VRAM 1.91 GB`**, `Drops 0`, zero artifacts.
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.7.1 (4 GB Laptop TDR Crash Fix + 1-Click `TdrDelay 30s` Button in PC Setup)

- **Fixed 4 GB GPU Load-Screen Crash (`DXGI_ERROR_DEVICE_REMOVED` / `"the gpu device instance has been suspended"`)**: scaled `SANGRIAVI_CARD_ROOM_FOR_TARGETS_MB` cleanly per VRAM tier (`0` on 2 GB, **`1024` on 4 GB** instead of `3072`, `2048` on 6–8 GB, `3072` on 12 GB+) so 4 GB laptops (GTX 1650 / RTX 2050 / RTX 3050 4 GB) don't hit a VRAM/TDR spike right as the 3D world loads.
- **1-Click `Set TdrDelay 30s` (`Fijar TdrDelay 30s`) Button in `PC Setup`**: sets Windows `TdrDelay=30` & `TdrDdiDelay=30` alongside the 1-click **DX12 VRAM Liberation (+10%)** button to prevent 2-second GPU driver timeouts (`0x887A0005`).
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.7.0 (Crisp `0.5x` Visual Upgrade on 2 GB + All 4 GPU Profiles Calibrated & Verified)

- **2.25× Sharper Default Visuals on `Ultra 2 GB` (`0.5` = `640×360` internal vs `0.3333` = `426×240`)**:
  - Thanks to native OptiSIX cutting GPU time by 2.6×–3.1×, `Ultra 2 GB` now runs at **`0.5` render scale** with trees ON, `150 m` chunks, `NoMainShadows+SolSuave`, `AF 4x`, `manualMipBias=0`, `SHARPEN=0.95`, and `bufMB=0` (keeping active textures inside GDDR5) — delivering **clean console-grade visuals** with rock-flat frametimes (`8.4–13.4 FPS` FG 2X UNI, `Drops 0`, `0` errors on GTX 750 Ti 2 GB).
- **All 4 Launcher Profiles Audited & Calibrated**:
  1. **`Ultra 2 GB`** (GTX 750 Ti / 1050 / MX): `720p @ 0.5`, OptiSIX Ultra (Trees ON, 150 m), `bufMB=0`, Soft FG 2X → best visual + FPS balance (`8.4–13.4 FG`).
  2. **`FPS máximos (2 GB)`**: `720p @ 0.3333`, OptiSIX Extreme (100 m, NoTrees/NoGrass, Pop 10%), `bufMB=0`, Soft FG 2X → peak speed (`11.0–15.2 FG`, `58.4 ms` GPU).
  3. **`Rendimiento (4–8 GB)`** (GTX 1650 / RTX 2050 / 2070 / 3050 / 4050 / 4060): `720p/900p @ 0.6667`, OptiSIX Balanced (sun shadows ON), `bufMB=384` + `COPYBACK_ELIDE=1`, calibrated low-VRAM `settings.xml` (`vehicleHDCount=0`, `maxTexUpgradesPerFrame=5`, `treeTessellationEnabled=false`, `mapMSAA=false`, `vrsEnabled=false`), safe `stretch` default unless `nvngx_dlss.dll` exists.
  4. **`Equilibrado (12 GB+)`** (RTX 3060 12G / 4070+ / RX 6800+): `1080p Native 1.0`, Full Shaders, Stock engine, `bufMB=768` + `COPYBACK_ELIDE=1`, untouched stock `settings.xml`.
- Includes flat ZIP layout, 1-click **DX12 VRAM Liberation (`+10%`)**, HAGS/Pagefile checks, custom shader cache folder (`SANGRIAVI_CACHE_DIR`), and full F4 Mod Menu (`9/9` streaming vehicles + `6` new toggles).
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.6.4 (2 GB VRAM Eviction Hotfix — Keeps Active Textures in GDDR5)

- **Reverted `SANGRIAVI_CARD_BUFFERS_MB` to `0` on 2 GB profiles** (`Ultra 2 GB` and `FPS máximos`): in dense 3D scenes with trees enabled (`3,000+` draws), reserving `192 MB` of card buffers on a `1.50 GB` DX12 budget evicted active textures to PCIe System RAM and spiked GPU time (`83 -> 150-276 ms`). Keeping `bufMB=0` on 2 GB GPUs preserves GDDR5 for active render targets and textures (4 GB+ GPUs keep `384-768 MB` card buffers + `COPYBACK_ELIDE=1`).
- **Removed aggressive `texLodScale_SLOD1..4` overrides** from 2 GB `settings.xml` so mid-distance buildings stay sharper.
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.6.2 (Flat ZIP Layout + 1-Click DX12 VRAM Liberation + HAGS/Pagefile Checks + 4–8 GB `settings.xml` Tier)

- **Flat ZIP Layout (`sangriavi.exe` right next to `SangriaVI-Launcher.exe`)**: eliminates `"sangriavi.exe not found"` issues completely — whether extracted with subfolders or flat into one folder.
- **PC Setup Diagnostics Upgraded**:
  - **1-Click DX12 VRAM Liberation (`dxgmms2.sys`)**: lowers Windows' default `15%` reserved VRAM buffer (`10%` frag / `5%` cap) to `4% / 2%` to free **+180–350 MB of real physical DX12 VRAM** on 2–4 GB GPUs after reboot.
  - **HAGS & SSD Pagefile Checks**: detects if HAGS (`HwSchMode=2`) is reserving 300–700 MB VRAM on 2–4 GB GPUs and checks Windows Pagefile allocation (`24–32 GB` recommended on SSD for 8–16 GB RAM PCs).
- **Calibrated 2 GB & 4–8 GB `settings.xml` Tiers**: automatically enforces `vehicleHDCount=0`, `maxTexUpgradesPerFrame=5`, `treeTessellationEnabled=false`, `mapMSAA=false`, `vrsEnabled=false`, `volumetricsRaymarchResolutionUnclamped=false`, and `shadowAlphaTintedShadows=false` on 2–8 GB GPUs (plus `texLodScale_SLOD1..4` on 2 GB) with zero quality loss.
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.6.1 (Custom Shader Cache Folder + Smarter Exe Detection + Safe RTX Upscaler Default)

- **Custom Shader Cache Folder (`SANGRIAVI_CACHE_DIR`)**: pick any drive/folder for the shader cache directly inside **Compiler / Compilador → Shader cache folder** (persisted in `sangriavi-launcher.ini` as `cacheDir=` and applied to both gameplay and **Preparar Shaders / warm**). Ideal for PCs with limited space on `C:`.
- **Smarter `sangriavi.exe` Detection & Clear ZIP Extraction Hint**: checks `target\play\sangriavi.exe`, `sangriavi.exe` beside the launcher, and `target\diag\sangriavi.exe`, with a clear ES/EN prompt if the user launched the `.exe` from inside the ZIP without extracting first.
- **Safe RTX Default Upscaler**: defaults to `stretch` unless `nvngx_dlss.dll` is present beside `sangriavi.exe`, preventing unnecessary DLSS init attempts on RTX 20/30/40 setups without the SDK DLL.
- **Launcher `--full-test`**: **`PASS=43 FAIL=0`**.

---

## v6.6.0 (Full F4 Mod Menu + All 9 Vehicles Fixed + OptiSIX Extreme 7.6 Native / 15.2 FG FPS + Anti-Smear Soft FG)

- **All 9 F4 Mod Menu Vehicle Spawners Fixed (`apps/sangriavi/src/game_actions.rs`, `crates/sangriavi-menu/src/tree.rs`)**:
  - Wired verified GTA VI `1.0.2.1` streaming natives (`IS_MODEL_VALID`, `REQUEST_MODEL`, `HAS_MODEL_LOADED`, MIT-credited to [0x000NULL/vicehook](https://github.com/0x000NULL/vicehook)) with non-blocking `PENDING_SPAWN` polling every 4 updates.
  - Replaced the 7 cut/invalid built-in cheat-table slots with **9 real verified `1.0.2.1` vehicle models** (from [ACDevkit/Kerosene](https://github.com/ACDevkit/Kerosene)): **Banshee** (Sports), **Emerus** (Super), **Gauntlet Hellfire** (Muscle), **Baller ST-D** (SUV), **Mesa** (Off-road), **Carbon RS** (Motorcycle), **Airgator** (Boat), **Buzzard** (Helicopter), and **Dodo** (Plane) — **all 9/9 live-verified `valid=true` → `HAS_MODEL_LOADED=true -> spawned!`**.
- **6 New Verified F4 Mod Menu Toggles + 3 Persistence/Action Fixes**:
  - Added working native implementations for **Seatbelt** (`vehicle.seatbelt`), **Infinite Ammo** (`weapons.infinite_ammo`), **No Traffic** (`world.no_traffic`), **No Pedestrians** (`world.no_peds`), **No Random Police** (`world.no_police`), and **Strong Wind** (`weather.wind`).
  - Fixed **Unlimited Stamina** (`player.stamina`) waking `work_waits()` every 30 updates, added automatic persistence for **No Ragdoll** & **Invisible**, and converted **Speed Boost (+45 m/s)** & **Super Jump (+8 m)** to clean one-shot `Action` items.
- **Soft FG 2X Fast-Turn Anti-Smear Guard (`crates/sangriavi-gpu/src/soft_fg.rs`)**:
  - Added a zero-cost `smoothstep(0.060, 0.018, sqrt(best))` motion-magnitude confidence dampener to eliminate melting/smearing artifacts during fast camera turns.
- **Engine & Launcher Throughput Tuning (`SANGRIAVI_JOIN_PARTS=16` + 75% Worker Thread Scaling + Smart Copyback Elision)**:
  - Raised `SANGRIAVI_JOIN_PARTS=16` and scaled `LAND/THIN/VIEW_THREADS` to `3/4` of logical cores (6 threads on 8T CPUs), plus enabled `SANGRIAVI_COPYBACK_ELIDE=1` exclusively on 4–12 GB+ GPUs (`_bufMB > 0`).
  - **Live 3D Verified on GTX 750 Ti 2 GB + i7-6700K**:
    - **Ultra 2 GB (Clean Visuals, Trees ON, 150 m)**: **`5.30 FPS` median native (`10.6–12 FPS` FG 2X UNI)**, `GPU 70.3 ms`, `1,696 draws`, `VRAM 2.05 GB`, `Drops 0`, `0` errors.
    - **FPS Máximos 2 GB (`OptiSIX Extreme`, 100 m, Pop 10%)**: **`5.61 FPS` avg / `7.60 FPS` max native (`11.2–15.2 FPS` FG 2X UNI)**, **`GPU 58.4 ms` (3.1× faster than pre-OptiSIX)**, **`1,312 draws` (-75%)**, `VRAM 2.01 GB`, `Drops 0`, `0` errors.
  - Launcher `--full-test`: **`PASS=42 FAIL=0`**.

---

## v6.5.0 (English UI + Native OptiSIX Draw-Call Reduction + Chunk Distance + RPF9 Bypass)

- **Live Español / English Launcher UI**: switch between Spanish and English live from the sidebar (`lang=es|en` persisted in `sangriavi-launcher.ini`), full UI/settings/tooltips/console/benchmark translation.
- **Native OptiSIX Engine Patcher (`crates/sangriavi-loader/src/optisix.rs`, MIT License — credited to [OptiJuegos/OptiSIX](https://github.com/OptiJuegos/OptiSIX))**:
  - Applies verified draw-call & graphics reduction patches directly to the mapped `game_scarlett_master.exe` image in memory — **no `Bink2Scarlett.dll` replacement needed**, zero risk to original game files.
  - **4 built-in presets** (`SANGRIAVI_OPTISIX=off|balanced|ultra|extreme|ini`): cuts contact/local/grass shadows, mirrors, trails, motion blur, post-FX, water foam, LODs, and population while keeping **Bloom (auto-exposure)** and **SSR (water reflections)** intact so water never turns black and daylight never blows out.
  - **Main Sun Shadows OFF + Soft Sun (`SANGRIAVI_NO_MAIN_SHADOWS=1` + automatic `SunReduction=1`)**: removes cascaded sun shadow maps while softening sun intensity (`2.0×`) for a massive GPU speedup with natural lighting.
  - **Minecraft-style Chunk / View Distance (`SANGRIAVI_VIEW_DIST`)**: configurable from `1000 m` down to `50 m` (`150 m` / `200 m` sweet spot on 2 GB GPUs) in both the launcher and the `F1` menu.
  - **Granular PC Customization** in **Settings → Graphics** and `F1`: Crowd & Traffic Density (`10%–100%`), Hide Trees (`SANGRIAVI_NO_TREES`), Hide Grass (`SANGRIAVI_NO_GRASS`), and **Native Custom `.RPF` Bypass (`SANGRIAVI_CUSTOM_RPF=1`, RPF9)** to load modded/compressed `.rpf` archives without replacing `Bink2Scarlett.dll`.
- **Memory Sweep Optimization (`SANGRIAVI_SWEEP_PRESSURE_MS=4000`)**: cuts heap sweep frequency under memory pressure from 1000 ms to 4000 ms, saving ~20–30 ms/frame of CPU prep time.
- **Calibrated 4-Tier GPU Profiles + Free Texture Sharpness**:
  - Removed broken `0.25` scale (Breakpad crash) and fixed `12 GB+` native `1.0` scale mapping.
  - Fixed blurry `settings.xml` overrides (`manualMipBias=0.0`, `AF=4x`, `decorationResolutionShift=1`, `SHARPEN=0.95`, `LOD 25%`) for crisp textures/signs at 0 ms GPU cost.
  - Verified on **GTX 750 Ti 2 GB + i7-6700K**: GPU avg **180.9 ms → 69.9 ms** (**2.6× faster**), draws **5,178–9,000 → 1,460–2,311/frame**, VRAM pressure **4.14 GB → 2.45 GB**, steady **9–11 FPS (`FG 2X UNI`, flat `1% min 5 fps`, `Drops 0`, `0` errors)** in open-world streets.
  - Launcher `--full-test`: **`PASS=42 FAIL=0`**.

---

## v6.4.2 (launcher: reuse the warmed shader cache with Fast Math off)

- **Launcher no longer sets `SANGRIAVI_FAST_MATH=0` when Fast Math is off** (`launcher\SangriaVILauncher.cs`). With the variable unset, the game uses the cache key `8711b4ea563b9830` (83,560 warmed pipelines) instead of an empty `=0` cache.
- **"Preparar Shaders" (warm) does the same**: it only sets `SANGRIAVI_FAST_MATH=1` when Fast Math is on, so it fills the same cache the game will read.
- **`--full-test` fixed**: `PASS=37 FAIL=0` (the old test expected `SANGRIAVI_FAST_MATH=0`; now it checks the variable is unset, plus a new test for `SANGRIAVI_FAST_MATH=1` when Fast Math is on).

---

## v6.4.1 hotfix ("Preparar Shaders" on a clean install)

- **`sangriavi warm` no longer dies with `os error 3` on a fresh install**: the cache `pipelines` folder did not exist yet and the tool failed before compiling anything (`apps/sangriavi/src/warm.rs` now creates it). With no pipelines known yet it prints a hint instead of failing.
- **The launcher now sets `SANGRIAVI_PIPELINE_BOOK=1`** when it starts the game, so the title's pipelines are written down (`known-pipelines.bin`). Play once, then **Preparar Shaders** has a list to compile ahead of a run.
- **Cached mesh fallback pipelines** (`pipeline.rs`): compute and pass-through host pipelines are kept instead of rebuilt.

---

## Highlights (`v6.6.0`)

- **GPU ALU Fast Math (`SANGRIAVI_FAST_MATH=1`)**: emits native `fmul` in `legacy_mul` (-10% to -24% GPU ALU instructions on weak & modern GPUs, isolated shader-cache fingerprint, toggleable in `Ajustes -> Motor`).
- **Driver Thread Pinning (`driverthreads.rs`) & RAM Working-Set Protection (`working_set.rs`)**: pins `"D3D Background Thread"`s to the last core at lowest priority and sets a soft 2–8 GB working-set floor (`SetProcessWorkingSetSizeEx`) to prevent Windows paging stutters.
- **Expanded Open-World `Ultra-Potato` `settings.xml` Cuts**: disables water tessellation, volumetrics, grass/long shadows, and tunes `smallCullThreshold=6.5` / `vehicleLodBias=2.0`.
- **Zero-Alloc Batched `ResourceBarrier` & Lock-Free View Hot Path (`v6.2`)**:
  - Stack-allocated `[Barrier; 16]` barrier batching in `list.rs` (eliminates ~900–2,000 per-frame heap allocations across recording threads).
  - Thread-local `SHAPE_NUMBERS` descriptor-view cache (up to 4,096/thread) bypassing `VIEWS.read()` & `BTreeMap` lookups on repeated placed-view creations, plus lock-wait contention telemetry (`contention.rs`).

- **100.00% Shader & Pipeline Coverage**:
  - `25,783 / 25,783` (`100.00%`) DXIL shader translation + `2,498 / 2,498` (`100.00%`) pre-warmed host PSOs (`10.6×` Turbo parallel compiler).
  - Full `SV_Barycentrics` lowering for DirectX 12 Feature Level `11_0` GPUs (Maxwell / Pascal).
- **Universal FL `11_0` HUD-Less 2× Frame Generation (`SANGRIAVI_SOFT_FG=1`)**:
  - Works on **any D3D12 Feature Level `11_0` GPU** (including GTX 750 Ti 2 GB, GTX 900/1000, RX 400/500) with **zero RTX / Optical Flow / SM 6.x dependency** (~11 MB VRAM).
  - Uses RAGE's real per-pixel `R16G16_FLOAT` motion vectors (`planes[0]` pure 3D scene) with 9-tap foreground dilation, $C^\infty$ smooth displacement capping, and photo-consistency fallback — then composites `planes[1]` (subtitles, minimap, compass, prompts) unwarped and razor-sharp on top of both real and interpolated frames.
  - Dedicated background pacer synchronized to the GPU fence using `CreateWaitableTimerExW(CREATE_WAITABLE_TIMER_HIGH_RESOLUTION)` for exact `dt/2` physical monitor cadence.
- **2 GB VRAM Playability Stack**:
  - **WDDM Residency Priority (`ID3D12Device1::SetResidencyPriority`)**: pins active RTs, DSVs, UAVs, and mesh buffers as `HIGH` inside GDDR5 while marking cold 64 MiB texture-pool slabs as `LOW` so they spill gracefully to System RAM.
  - **Idle Pool Trim (`SANGRIAVI_RIPE_BLOCKS=2`)**: reclaims ~640 MiB of idle pre-allocated VRAM on `<= 3 GiB` GPUs.
  - **Double-Buffered Compute Mesh Ring (`SANGRIAVI_MESH_BUFFERS=2`)** for overlapping compute mesh emulation + rasterization.
  - **`PS_BakeDecorations_*` Face-Bake Guarantee**: character skin/face bakes are always `required` so faces never bake black under memory pressure (`passes that made none for lack of room: 0`).
- **Zero-Stutter Real-Time Audio**:
  - Elevates XMA decoder, Opus APU, and DSP audio threads to `THREAD_PRIORITY_TIME_CRITICAL` + Windows **MMCSS `"Pro Audio"`** (`avrt.dll`) with zero per-packet heap allocations.
- **Live 3-Family Button Prompts (`Teclado/Ratón`, `Xbox`, `PlayStation`)**:
  - Automatic live switching based on the last active input device (includes 1-click `.gfx` prompt generator in the launcher using your own local game files).
- **Native Pro Launcher (`SangriaVI-Launcher.exe`)**:
  - Custom frameless dark WPF UI with automatic GPU/VRAM/CPU/Driver detection, 4 audited hardware profiles (`Ultra 2 GB`, `FPS máximos`, `Rendimiento 4-8 GB`, `Equilibrado 12 GB+`), integrated 1-click shader pre-compiler, live F1/F3/F4 (`6,805` RAGE natives) controls, and built-in benchmark analyzer.

---

## Quick Start

1. Download **`SangriaVI-v6.7.1-win64.zip`** from the [Releases](https://github.com/y4m3n09/SangriaVI/releases) page and extract it to a folder (e.g. `D:\SangriaVI`).
2. Run **`SangriaVI-Launcher.exe`**.
3. Point to your local `game_scarlett_master.exe` (no copyrighted game files are included or distributed).
4. Optional: In `Ajustes -> Runtimes`, click **Regenerar Iconos (.gfx)** to generate live Keyboard/Xbox/PlayStation button prompts from your local `data.rpf`.
5. Click **Jugar** (`F1` = Live Graphics Menu · `F3` = Performance HUD · `F4` = Mod Menu).

---

## Building from Source

```powershell
# Build engine (Thin-LTO + AVX2)
cargo build --profile play --bin sangriavi

# Build native C# WPF Launcher (.NET Framework 4.x csc.exe)
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /optimize+ /out:SangriaVI-Launcher.exe /win32icon:launcher\sangriavi.ico launcher\SangriaVILauncher.cs /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Management.dll /r:System.Windows.Forms.dll
```

## License & Credits

Licensed under **GNU General Public License v3.0 (GPL-3.0)**. See [LICENSE](LICENSE).
Includes native GTA VI 1.0.2.1 draw-call/graphics & RPF9 patch sites adapted from [OptiJuegos/OptiSIX](https://github.com/OptiJuegos/OptiSIX) (**MIT License**, Copyright (c) 2026 OptiJuegos), and GPL-3.0 performance ideas inspired by the open-source GTA VI PC compatibility community (including `Kosko4578/yotikz` lock-wait & view-cache optimizations).

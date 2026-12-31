//! In-memory RAGE 9 Engine Graphical Tweaks (`0x6F8` settings block hook) for GTA VI `1.0.2.1`.
//!
//! Hooks `frame_settings_mgr_apply(manager, block, flag)` at RVA `0x1D7_0C40` (credited to
//! TrustNo1/Darner & CoinTosser/Hustler, GPL-3.0-or-later) to lower hidden engine-side graphics,
//! volumetric, lighting, hair-sim, shadow, water, and texture-streaming quality parameters
//! directly inside the engine's live `0x6F8` settings block before the renderer schedules passes.
//!
//! Controlled by `SANGRIAVI_ENGINE_TWEAKS`:
//! - `off` / `0` / unset : disabled (stock engine settings block).
//! - `low`               : lowers volumetrics, lighting, GI, reflections, hair sim/budget, POM,
//!                         tessellation, water sim, and RT shadows (ideal for 4-8 GB GPUs).
//! - `ultra_low`/`potato`: `low` plus directional/local/grass/soft shadows, texture limits,
//!                         tree/imposter/water quality, and grass LOD (ideal for 2 GB GPUs).

use std::sync::atomic::{AtomicU8, AtomicUsize, Ordering};

use windows_sys::Win32::System::Diagnostics::Debug::FlushInstructionCache;
use windows_sys::Win32::System::Memory::{
    MEM_COMMIT, MEM_RESERVE, PAGE_EXECUTE_READWRITE, VirtualAlloc, VirtualProtect,
};
use windows_sys::Win32::System::Threading::GetCurrentProcess;

use crate::hooks;

/// Environment variable selecting the engine settings block tweak tier (`off`, `low`, `ultra_low`).
pub(crate) const ENGINE_TWEAKS_ENV: &str = "SANGRIAVI_ENGINE_TWEAKS";

/// Environment variable selecting extra verified tweaks on top of any tier, a
/// comma-separated list of: `mb` (the title's motion blur off, matching the
/// motion-blur shaders already skipped), `decor` (decoration textures at half
/// resolution), `texdist` (texture detail distances halved: detail drops
/// sooner, less texture bandwidth), `cull` (object detail distance halved and
/// small objects culled below 1.0), `lens` (lens flares at quarter
/// resolution), `time` (time-of-day quality low). Needs
/// `SANGRIAVI_ENGINE_TWEAKS` on (the hook is only installed then).
///
/// Offsets verified for build `1.0.2.1` in TrustNo1/Darner
/// `crates/darner-game/src/settings.rs` (GPL-3.0-or-later), fields our table
/// did not patch yet; nothing here overlaps the offsets patched above.
pub(crate) const EXTRA_TWEAKS_ENV: &str = "SANGRIAVI_EXTRA_TWEAKS";

/// Bit flags of [`EXTRA_TWEAKS_ENV`].
const X_MB: u8 = 1;
const X_DECOR: u8 = 2;
const X_TEXDIST: u8 = 4;
const X_CULL: u8 = 8;
const X_LENS: u8 = 16;
const X_TIME: u8 = 32;

/// Active extra tweaks ([`EXTRA_TWEAKS_ENV`]).
static EXTRA: AtomicU8 = AtomicU8::new(0);

fn parse_extra(val: &str) -> u8 {
    let mut flags = 0u8;
    for token in val.split(',') {
        flags |= match token.trim().to_ascii_lowercase().as_str() {
            "mb" | "motionblur" | "motion_blur" => X_MB,
            "decor" | "decoration" => X_DECOR,
            "texdist" | "texture_distance" => X_TEXDIST,
            "cull" | "cull_small" => X_CULL,
            "lens" | "lensflares" => X_LENS,
            "time" | "timecycle" => X_TIME,
            _ => 0,
        };
    }
    flags
}

const APPLY_RVA: usize = 0x1D7_0C40;
/// `push r15; push r14; push r13; push r12; push rsi; push rdi; push rbp; push rbx` (12 bytes, no RIP-rel).
const APPLY_ENTRY: [u8; 12] = [0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x56, 0x57, 0x55, 0x53];

/// Active tweak mode: 0 = off, 1 = low, 2 = ultra_low.
static MODE: AtomicU8 = AtomicU8::new(0);
/// Executable trampoline address for calling original `frame_settings_mgr_apply`.
static ORIGINAL: AtomicUsize = AtomicUsize::new(0);
/// Counts how many times `apply_hook` has patched a settings block.
static APPLIED_COUNT: AtomicUsize = AtomicUsize::new(0);

#[inline]
unsafe fn write_i32(block: *mut u8, offset: usize, val: i32) {
    // SAFETY: `block` is a valid `0x6F8`-byte engine settings block.
    unsafe { (block.add(offset) as *mut i32).write_unaligned(val) };
}

#[inline]
unsafe fn write_f32(block: *mut u8, offset: usize, val: f32) {
    // SAFETY: `block` is a valid `0x6F8`-byte engine settings block.
    unsafe { (block.add(offset) as *mut f32).write_unaligned(val) };
}

#[inline]
unsafe fn write_bool(block: *mut u8, offset: usize, val: bool) {
    // SAFETY: `block` is a valid `0x6F8`-byte engine settings block.
    unsafe { block.add(offset).write(u8::from(val)) };
}

unsafe fn patch_settings_block(block: *mut u8, mode: u8) {
    if block.is_null() || mode == 0 {
        return;
    }
    // SAFETY: offsets verified for build 1.0.2.1 `0x6F8`-byte `frame_settings_mgr_apply` block.
    // Note: `subsurface_scatter_quality` (0x4c8) and `water_reflection_ssr` (0x5f8) are left
    // untouched so character skin and water never turn black.
    unsafe {
        // Tier 1 (`low`): safe high-impact GPU/VRAM savings for 2-8 GB GPUs.
        write_i32(block, 0x4a8, 0); // global_illumination_quality = low
        write_i32(block, 0x4b4, 0); // lighting_quality = low
        write_i32(block, 0x4bc, 0); // mirror_quality = low
        write_i32(block, 0x4c0, 0); // particle_quality = low
        write_i32(block, 0x4c4, 0); // reflection_quality = low
        write_i32(block, 0x4d0, 0); // tessellation = low
        write_i32(block, 0x4d8, 0); // volumetrics_quality = low
        write_i32(block, 0x4f8, 0); // bvh_quality = low
        write_i32(block, 0x500, 0); // decal_quality = low
        write_i32(block, 0x508, 0); // deepsurface_quality = low
        write_i32(block, 0x514, 0); // fur_display_quality = low
        write_i32(block, 0x51c, 0); // hair_gpu_memory_budget = low
        write_i32(block, 0x520, 0); // hair_simulation_quality = low
        write_i32(block, 0x584, 0); // pom_quality = low
        write_i32(block, 0x588, 0); // rt_directional_shadows = low
        write_i32(block, 0x58c, 0); // rt_local_shadows = low
        write_bool(block, 0x590, false); // rt_lod_light_shadows = off
        write_bool(block, 0x591, false); // rt_dynamic_shadows = off
        write_bool(block, 0x5a0, false); // shadow_alpha_tinted_shadows = off
        write_bool(block, 0x5a8, false); // shadow_long_shadows = off
        write_bool(block, 0x5a9, false); // shadow_particle_shadows = off
        write_i32(block, 0x5b8, 1); // ssro_sample_count = 1
        write_bool(block, 0x5cc, false); // tree_tessellation_enabled = off
        write_i32(block, 0x5dc, 0); // vehicle_hd_count = 0
        write_i32(block, 0x5e0, 0); // volumetrics_lighting_quality = low
        write_i32(block, 0x5e4, 0); // volumetrics_raymarch_quality = low
        write_bool(block, 0x5e8, false); // volumetrics_raymarch_resolution_unclamped = off
        write_i32(block, 0x5ec, 0); // water_lighting_quality = low
        write_i32(block, 0x5f0, 256); // water_reflection_res_x = 256
        write_i32(block, 0x5f4, 128); // water_reflection_res_y = 128
        write_i32(block, 0x604, 0); // water_simulation_quality = low
        write_i32(block, 0x608, 0); // water_surface_wave_sim_quality = low
        write_i32(block, 0x60c, 0); // water_tessellation_quality = low
        write_bool(block, 0x618, false); // map_msaa = off
        write_bool(block, 0x619, false); // vrs_enabled = off

        if mode >= 2 {
            // Tier 2 (`ultra_low` / `potato`): extra shadow, streaming & world-detail cuts for 2 GB GPUs.
            write_i32(block, 0x4a0, 0); // directional_shadow_quality = low
            write_i32(block, 0x4b8, 0); // local_shadow_quality = low
            write_i32(block, 0x4dc, 0); // water_quality = low
            write_i32(block, 0x4f4, 0); // alpha_transmission = low
            write_f32(block, 0x50c, 0.0); // directional_screen_space_shadow_quality = 0
            write_f32(block, 0x518, 0.25); // grass_lod = 0.25
            write_i32(block, 0x560, 2); // texture_upgrades_a_frame = 2
            write_i32(block, 0x564, 0); // texture_streaming_quality = low
            write_i32(block, 0x57c, 0); // people_texture_limit = low
            write_i32(block, 0x580, 0); // people_props_texture_limit = low
            write_i32(block, 0x59c, 0); // shadow_alpha_shadow_quality = low
            write_i32(block, 0x5a4, 0); // shadow_grass_shadows = low
            write_i32(block, 0x5ac, 0); // shadow_soft_shadows = low
            write_i32(block, 0x5c8, 0); // tree_quality = low
            write_i32(block, 0x5d0, 0); // imposter_quality = low
            write_i32(block, 0x5d8, 0); // vehicle_texture_limit = low
            write_i32(block, 0x610, 0); // weapon_texture_limit = low
            write_f32(block, 0x614, 0.0); // world_height_shadow_quality = 0
        }

        // Extra verified tweaks (`SANGRIAVI_EXTRA_TWEAKS`), on top of any tier.
        let extra = EXTRA.load(Ordering::Relaxed);
        if extra & X_MB != 0 {
            write_bool(block, 0x56c, false); // motion_blur = off (the motion-blur shaders are skipped anyway)
        }
        if extra & X_DECOR != 0 {
            write_i32(block, 0x504, 1); // decoration_texture_shift = 1 (decorations at half resolution)
        }
        if extra & X_TEXDIST != 0 {
            write_f32(block, 0x528, 0.5); // texture_distance_all = 0.5
            write_f32(block, 0x538, 0.5); // texture_distance_buildings = 0.5
            write_f32(block, 0x53c, 0.5); // texture_distance_objects = 0.5
            write_f32(block, 0x548, 0.5); // texture_distance_distant = 0.5
        }
        if extra & X_CULL != 0 {
            write_f32(block, 0x524, 0.5); // object_detail_distance = 0.5
            write_f32(block, 0x55c, 1.0); // small_cull_threshold = 1.0 (small objects not drawn)
        }
        if extra & X_LENS != 0 {
            write_i32(block, 0x568, 2); // lens_flares_screen_res_div_exponent = 2 (quarter resolution)
        }
        if extra & X_TIME != 0 {
            write_i32(block, 0x61c, 0); // timecycle_quality = low
        }
    }
}

extern "system" fn apply_hook(manager: usize, block: *mut u8, flag: u32) -> u64 {
    let mode = MODE.load(Ordering::Relaxed);
    if mode > 0 && !block.is_null() {
        // SAFETY: `frame_settings_mgr_apply` receives the `0x6F8`-byte settings block in `rdx`.
        unsafe { patch_settings_block(block, mode) };
        let n = APPLIED_COUNT.fetch_add(1, Ordering::Relaxed) + 1;
        if n <= 3 {
            tracing::info!(
                mode = if mode >= 2 { "ultra_low" } else { "low" },
                call = n,
                "engine_tweaks: patched 0x6F8 RAGE 9 settings block in frame_settings_mgr_apply"
            );
        }
    }
    let orig = ORIGINAL.load(Ordering::Acquire);
    // SAFETY: `orig` is our executable trampoline pointing to the original function body.
    let f: extern "system" fn(usize, *mut u8, u32) -> u64 = unsafe { std::mem::transmute(orig) };
    f(manager, block, flag)
}

fn parse_mode() -> u8 {
    let Ok(val) = std::env::var(ENGINE_TWEAKS_ENV) else {
        return 0;
    };
    match val.trim().to_ascii_lowercase().as_str() {
        "1" | "low" | "medium" => 1,
        "2" | "ultra_low" | "ultralow" | "potato" | "extreme" => 2,
        _ => 0,
    }
}

/// Installs the `frame_settings_mgr_apply` hook when `SANGRIAVI_ENGINE_TWEAKS` is enabled.
///
/// # Safety
/// `base` must be the mapped `1.0.2.1` title executable verified against `hash`, before title code runs.
pub(crate) unsafe fn install(base: usize, hash: &blake3::Hash) -> bool {
    if !hooks::is_build_1_0_2_1(hash) {
        return false;
    }
    let mode = parse_mode();
    if mode == 0 {
        return false;
    }
    if let Ok(val) = std::env::var(EXTRA_TWEAKS_ENV) {
        let extra = parse_extra(&val);
        if extra != 0 {
            EXTRA.store(extra, Ordering::Release);
            tracing::info!(
                extra = format_args!("{:08b}", extra),
                "engine_tweaks: extra verified tweaks active (SANGRIAVI_EXTRA_TWEAKS)"
            );
        }
    }

    let target = (base + APPLY_RVA) as *mut u8;
    // SAFETY: `APPLY_RVA` is inside the `.text` section of verified build `1.0.2.1`.
    let current = unsafe { std::slice::from_raw_parts(target, APPLY_ENTRY.len()) };
    if current != APPLY_ENTRY {
        tracing::warn!(
            rva = format_args!("{APPLY_RVA:#x}"),
            "engine_tweaks: frame_settings_mgr_apply prologue mismatch; hook skipped"
        );
        return false;
    }

    // Allocate 24-byte RWX trampoline: [12 original prologue bytes] + [mov rax, cont; jmp rax].
    // SAFETY: Win32 VirtualAlloc for a tiny executable trampoline.
    let tramp = unsafe { VirtualAlloc(std::ptr::null(), 64, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE) } as *mut u8;
    if tramp.is_null() {
        tracing::warn!("engine_tweaks: VirtualAlloc for trampoline failed");
        return false;
    }
    let cont = (base + APPLY_RVA + APPLY_ENTRY.len()) as u64;
    let mut stub = [0u8; 24];
    stub[..12].copy_from_slice(&APPLY_ENTRY);
    stub[12] = 0x48; // mov rax, imm64
    stub[13] = 0xB8;
    stub[14..22].copy_from_slice(&cont.to_le_bytes());
    stub[22] = 0xFF; // jmp rax
    stub[23] = 0xE0;
    // SAFETY: `tramp` is freshly allocated 64-byte RWX memory.
    unsafe {
        std::ptr::copy_nonoverlapping(stub.as_ptr(), tramp, stub.len());
        FlushInstructionCache(GetCurrentProcess(), tramp as _, stub.len());
    }

    ORIGINAL.store(tramp as usize, Ordering::Release);
    MODE.store(mode, Ordering::Release);

    // Patch target with 12-byte `mov rax, apply_hook; jmp rax`.
    let hook_addr = apply_hook as extern "system" fn(usize, *mut u8, u32) -> u64 as usize as u64;
    let mut detour = [0u8; 12];
    detour[0] = 0x48;
    detour[1] = 0xB8;
    detour[2..10].copy_from_slice(&hook_addr.to_le_bytes());
    detour[10] = 0xFF;
    detour[11] = 0xE0;

    let mut old = 0u32;
    // SAFETY: temporarily making the 12-byte prologue writable, then restoring protection.
    if unsafe { VirtualProtect(target as _, detour.len(), PAGE_EXECUTE_READWRITE, &mut old) } == 0 {
        tracing::warn!("engine_tweaks: VirtualProtect failed");
        return false;
    }
    // SAFETY: target is writable and verified 12 bytes long.
    unsafe {
        std::ptr::copy_nonoverlapping(detour.as_ptr(), target, detour.len());
        VirtualProtect(target as _, detour.len(), old, &mut old);
        FlushInstructionCache(GetCurrentProcess(), target as _, detour.len());
    }
    tracing::info!(
        mode = if mode >= 2 { "ultra_low" } else { "low" },
        rva = format_args!("{APPLY_RVA:#x}"),
        "engine_tweaks: hooked frame_settings_mgr_apply (0x6F8 RAGE 9 graphical tweaks active)"
    );
    true
}

/// Ported from CheatoOfficial/PascalVODKA (`181515b8c67e`, GPL-3.0-or-later):
/// Optional scale (`0.1..=1.5`, default off/1.0) for distant fine car-part detail distance
/// (`SANGRIAVI_CAR_DETAIL`). Cuts vehicle LOD draw calls at distance on 2-8 GB GPUs.
pub(crate) const CAR_DETAIL_ENV: &str = "SANGRIAVI_CAR_DETAIL";
const CAR_DETAIL_RVA: usize = 0x04E6_FB30;
/// `push rsi; sub rsp, 0x30; vmovaps [rsp + 0x20], xmm6` (11 bytes, no RIP-relative operands).
const CAR_DETAIL_ENTRY: [u8; 11] = [0x56, 0x48, 0x83, 0xEC, 0x30, 0xC5, 0xF8, 0x29, 0x74, 0x24, 0x20];
static CAR_DETAIL_SHARE: std::sync::atomic::AtomicU32 = std::sync::atomic::AtomicU32::new(1.0_f32.to_bits());
static CAR_DETAIL_ORIGINAL: AtomicUsize = AtomicUsize::new(0);

#[unsafe(naked)]
unsafe extern "system" fn car_detail_hook() -> f32 {
    core::arch::naked_asm!(
        "pushfq",
        "sub rsp, 0x20",
        "call qword ptr [rip + {original}]",
        "mulss xmm0, dword ptr [rip + {share}]",
        "add rsp, 0x20",
        "popfq",
        "ret",
        original = sym CAR_DETAIL_ORIGINAL,
        share = sym CAR_DETAIL_SHARE,
    );
}

unsafe fn alloc_near(target: usize) -> *mut u8 {
    let base_slot = (target & !0xFFFF) as isize;
    for step in 1..=256isize {
        for dir in [1isize, -1isize] {
            let cand = base_slot.wrapping_add(dir * step * 0x100_0000);
            if cand <= 0x10000 {
                continue;
            }
            let diff = (cand as i128) - (target as i128);
            if diff.abs() > 0x7000_0000 {
                continue;
            }
            // SAFETY: probing free address range near image for a 64 KiB RWX stub.
            let p = unsafe { VirtualAlloc(cand as *const _, 4096, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE) } as *mut u8;
            if !p.is_null() {
                return p;
            }
        }
    }
    std::ptr::null_mut()
}

/// Installs the optional `SANGRIAVI_CAR_DETAIL` distance-scaling hook on build `1.0.2.1`.
///
/// # Safety
/// `base` is the mapped image whose original BLAKE3 is `hash`, and no title code is running yet.
pub(crate) unsafe fn install_car_detail(base: usize, hash: &blake3::Hash) -> bool {
    if !hooks::is_build_1_0_2_1(hash) {
        return false;
    }
    let Ok(raw) = std::env::var(CAR_DETAIL_ENV) else {
        return false;
    };
    let trimmed = raw.trim();
    if trimmed.is_empty() || trimmed.eq_ignore_ascii_case("off") {
        return false;
    }
    let Ok(val) = trimmed.parse::<f32>() else {
        tracing::warn!(value = trimmed, "car_detail: invalid SANGRIAVI_CAR_DETAIL value; ignored");
        return false;
    };
    if !val.is_finite() || val <= 0.0 || (val - 1.0).abs() < 1e-4 {
        return false;
    }
    let scale = val.clamp(0.1, 1.5);
    let target_addr = base + CAR_DETAIL_RVA;
    let target = target_addr as *mut u8;
    // SAFETY: `CAR_DETAIL_RVA` is verified inside `.text` of build `1.0.2.1`.
    let current = unsafe { std::slice::from_raw_parts(target, CAR_DETAIL_ENTRY.len()) };
    if current != CAR_DETAIL_ENTRY {
        tracing::warn!(rva = format_args!("{CAR_DETAIL_RVA:#x}"), "car_detail: prologue mismatch; skipped");
        return false;
    }
    // SAFETY: allocates a tiny RWX stub within +/-2 GiB of `target_addr`.
    let stub = unsafe { alloc_near(target_addr) };
    if stub.is_null() {
        tracing::warn!("car_detail: could not allocate near RWX stub; skipped");
        return false;
    }
    let cont = (target_addr + CAR_DETAIL_ENTRY.len()) as u64;
    let hook_addr = car_detail_hook as unsafe extern "system" fn() -> f32 as usize as u64;
    // Offset +0: trampoline = [11 original bytes] + [FF 25 00 00 00 00] + [cont_u64] (25 bytes)
    let mut tramp = [0u8; 25];
    tramp[..11].copy_from_slice(&CAR_DETAIL_ENTRY);
    tramp[11..17].copy_from_slice(&[0xFF, 0x25, 0x00, 0x00, 0x00, 0x00]);
    tramp[17..25].copy_from_slice(&cont.to_le_bytes());
    // Offset +32: relay = [FF 25 00 00 00 00] + [hook_addr_u64] (14 bytes)
    let mut relay = [0u8; 14];
    relay[..6].copy_from_slice(&[0xFF, 0x25, 0x00, 0x00, 0x00, 0x00]);
    relay[6..14].copy_from_slice(&hook_addr.to_le_bytes());
    let relay_addr = (stub as usize) + 32;
    let rel = (relay_addr as isize) - ((target_addr + 5) as isize);
    let Ok(rel32) = i32::try_from(rel) else {
        tracing::warn!("car_detail: relay out of rel32 range; skipped");
        return false;
    };
    // SAFETY: writing executable trampoline and relay into freshly allocated RWX page.
    unsafe {
        std::ptr::copy_nonoverlapping(tramp.as_ptr(), stub, tramp.len());
        std::ptr::copy_nonoverlapping(relay.as_ptr(), stub.add(32), relay.len());
        FlushInstructionCache(GetCurrentProcess(), stub as _, 64);
    }
    CAR_DETAIL_ORIGINAL.store(stub as usize, Ordering::Release);
    CAR_DETAIL_SHARE.store(scale.to_bits(), Ordering::Release);

    let mut patch = [0x90u8; 11];
    patch[0] = 0xE9;
    patch[1..5].copy_from_slice(&rel32.to_le_bytes());
    let mut old = 0u32;
    // SAFETY: temporarily making the 11-byte prologue writable, then restoring protection.
    if unsafe { VirtualProtect(target as _, patch.len(), PAGE_EXECUTE_READWRITE, &mut old) } == 0 {
        tracing::warn!("car_detail: VirtualProtect failed");
        return false;
    }
    // SAFETY: target is writable and verified 11 bytes long.
    unsafe {
        std::ptr::copy_nonoverlapping(patch.as_ptr(), target, patch.len());
        VirtualProtect(target as _, patch.len(), old, &mut old);
        FlushInstructionCache(GetCurrentProcess(), target as _, patch.len());
    }
    tracing::info!(
        scale,
        rva = format_args!("{CAR_DETAIL_RVA:#x}"),
        "car_detail: distance scaled (PascalVODKA 181515b8; SANGRIAVI_CAR_DETAIL)"
    );
    true
}
